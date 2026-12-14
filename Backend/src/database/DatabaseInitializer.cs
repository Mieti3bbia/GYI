using FYI.Demo;
using GYI.src.enumerations;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>
/// Applies the <c>init.sql</c> schema and, in development, provisions the demo editors and seed data.
/// </summary>
public sealed class DatabaseInitializer(
    NpgsqlDataSource dataSource,
    IWebHostEnvironment environment,
    IConfiguration configuration,
    ILogger<DatabaseInitializer> logger)
{
    /// <summary>
    /// Runs the schema script and development provisioning inside a single transaction.
    /// </summary>
    /// <returns><see langword="true"/> when initialization succeeded; otherwise <see langword="false"/>.</returns>
    public async Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            // Keep schema changes, theme migration and demo data atomic across concurrent startups.
            await using var migrationLock = transaction.Command("SELECT pg_advisory_xact_lock(1330661705, 1)");
            await migrationLock.ExecuteNonQueryAsync(cancellationToken);

            await ExecuteScriptAsync(transaction, "init.sql", cancellationToken);
            await ExecuteScriptAsync(transaction, "itinerary-themes.sql", cancellationToken,
                new NpgsqlParameter("themes", ItineraryThemes.Labels.ToArray()));

            if (environment.IsDevelopment() && !await ProvisionDemoAsync(transaction, cancellationToken))
                return false;

            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation("Schema fyi initialized.");
            return true;
        }
        catch (NpgsqlException exception)
        {
            logger.LogError(
                "PostgreSQL connection, query, or initialization failed. " +
                "Error Type: {ErrorType}. SQLSTATE: {SqlState}. Cause: {CauseType}.",
                exception.GetType().Name,
                exception.SqlState,
                exception.InnerException?.GetType().Name);
            return false;
        }
    }

    private async Task<bool> ProvisionDemoAsync(NpgsqlTransaction transaction, CancellationToken ct)
    {
        var accounts = DemoAccounts.All;
        var count = await ExecuteScriptAsync(transaction, "seed-accounts.sql", ct,
            new NpgsqlParameter("ids", accounts.Select(user => user.Id).ToArray()),
            new NpgsqlParameter("first_names", accounts.Select(user => user.FirstName).ToArray()),
            new NpgsqlParameter("last_names", accounts.Select(user => user.LastName).ToArray()),
            new NpgsqlParameter("emails", accounts.Select(user => user.Email).ToArray()),
            new NpgsqlParameter("roles", accounts.Select(user => user.Role).ToArray()));
        if (count != accounts.Count)
        {
            logger.LogError("A demo account UUID is already assigned to a different user.");
            return false;
        }

        if (configuration.GetValue<bool>("Demo:SeedStops"))
            await ExecuteScriptAsync(transaction, "seed-marche.sql", ct,
                new NpgsqlParameter("editor", DemoAccounts.Editor.Id));
        return true;
    }

    private static async Task<int> ExecuteScriptAsync(NpgsqlTransaction transaction, string file,
        CancellationToken ct, params NpgsqlParameter[] parameters)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", file);
        var sql = await File.ReadAllTextAsync(path, ct);
        await using var command = transaction.Command(sql);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync(ct);
    }
}
