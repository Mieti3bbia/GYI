using FYI.Application;
using FYI.Managers.Database;
using Npgsql;

// Fill local configuration from .env while giving the process environment precedence.
var envPath = Path.Combine(Environment.CurrentDirectory, ".env");
if (File.Exists(envPath))
{
    using var envFile = File.OpenRead(envPath);
    DotNetEnv.Env.Load(envFile, new DotNetEnv.LoadOptions(clobberExistingVars: false));
}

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
builder.Services.AddSingleton<ISharedRouteStore, SharedRouteStore>();

await using var app = builder.Build();

// Complete schema initialization before the server starts accepting requests.
var initializer = app.Services.GetRequiredService<DatabaseInitializer>();
if (!await initializer.InitializeAsync())
{
    return 1;
}

// The controller routes use demo session identities and are exposed in development.
if (app.Environment.IsDevelopment())
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
}

await app.RunAsync();
return 0;
