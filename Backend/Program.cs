using FYI.Application;
using FYI.Demo;
using FYI.Managers.Database;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddApiSessions();

// Validate the database setting before building services that depend on it.
string connectionString;
try
{
    connectionString = DatabaseConfiguration.CreateConnectionString(
        builder.Configuration.GetConnectionString("Postgres"), builder.Configuration["url"]);
}
catch (FormatException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

// Share the PostgreSQL data source and bind the controller interfaces to their real stores.
builder.Services.AddSingleton<NpgsqlDataSource>(
    _ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<IItineraryStore, PostgresDBService>();
builder.Services.AddSingleton<IEconomicStopStore, EconomicStopsService>();
builder.Services.AddSingleton<IRatingStore, RatingStore>();
builder.Services.AddSingleton<IPackageStore, PackageStore>();
builder.Services.AddSingleton<ISharedRouteStore, SharedRouteStore>();

await using var app = builder.Build();

// Complete schema initialization before the server starts accepting requests.
var initializer = app.Services.GetRequiredService<DatabaseInitializer>();
if (!await initializer.InitializeAsync())
{
    return 1;
}

// The controller routes use the local demo accounts.
if (DemoEditor.IsEnabled(app.Environment))
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
}

await app.RunAsync();
return 0;
