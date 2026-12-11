using GYI.Application;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Npgsql;

var envPath = Path.Combine(Environment.CurrentDirectory, ".env");
if (File.Exists(envPath))
{
    using var envFile = File.OpenRead(envPath);
    DotNetEnv.Env.Load(envFile, new DotNetEnv.LoadOptions(clobberExistingVars: false));
}

var createUser = args.Length == 1 && args[0] == "--create-user";
var createDefaultUsers = args.Length == 1 && args[0] == "--create-default-users";
var provisioning = createUser || createDefaultUsers;
var builder = WebApplication.CreateBuilder(provisioning ? [] : args);
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthorization();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => SessionCookie.Configure(options, builder.Environment.IsDevelopment()));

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

builder.Services.AddSingleton<NpgsqlDataSource>(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<DraftStore>();
builder.Services.AddSingleton<IStopStore, StopStore>();
builder.Services.AddSingleton<IUserStore, UserStore>();
builder.Services.AddSingleton<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddSingleton<SecurityManager>();

await using var app = builder.Build();
var initializer = app.Services.GetRequiredService<DatabaseInitializer>();
if (!await initializer.InitializeAsync()) return 1;

if (createUser)
    return await UserProvisioner.RunAsync(
        app.Services.GetRequiredService<IUserStore>(),
        app.Services.GetRequiredService<IPasswordHasher<UserAccount>>());
if (createDefaultUsers)
    return await UserProvisioner.RunDefaultUsersAsync(
        app.Services.GetRequiredService<IUserStore>(),
        app.Services.GetRequiredService<IPasswordHasher<UserAccount>>());

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();
return 0;
