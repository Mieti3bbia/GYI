using GYI.Application;
using GYI.Managers.Database;
using GYI.src.factories;
using GYI.DataModels.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

var envPath = Path.Combine(Environment.CurrentDirectory, ".env");
if (File.Exists(envPath))
{
    using var envFile = File.OpenRead(envPath);
    DotNetEnv.Env.Load(envFile, new DotNetEnv.LoadOptions(clobberExistingVars: false));
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
var signingKey = builder.Configuration["Authentication:Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) && builder.Environment.IsDevelopment())
{
    signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    Console.WriteLine("Using an ephemeral development JWT key; tokens expire when the app restarts.");
}
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    throw new InvalidOperationException(
        "Configure Authentication:Jwt:SigningKey with at least 32 bytes before starting the API.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = JwtTokenIssuer.Issuer,
        ValidateAudience = true,
        ValidAudience = JwtTokenIssuer.Audience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        NameClaimType = "email",
        RoleClaimType = "role"
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            context.Token = context.Request.Cookies[JwtTokenIssuer.CookieName];
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();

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

builder.Services.AddSingleton<NpgsqlDataSource>(
    _ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<IDBService, PostgresDBService>();
builder.Services.AddSingleton<DBManager>();
builder.Services.AddSingleton<ItineraryFactory>();
builder.Services.AddSingleton<SecurityManager>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<AuthenticationManager>();
builder.Services.AddSingleton(new JwtTokenIssuer(signingKey));
builder.Services.AddSingleton<Coordinator>();

await using var app = builder.Build();

var initializer = app.Services.GetRequiredService<DatabaseInitializer>();
if (!await initializer.InitializeAsync())
{
    return 1;
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();
return 0;
