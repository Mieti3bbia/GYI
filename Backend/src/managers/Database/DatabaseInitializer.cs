using Npgsql;

namespace GYI.Managers.Database;

/// <summary>
/// Applies the database schema and application roles.
/// </summary>
public sealed class DatabaseInitializer(
    NpgsqlDataSource dataSource,
    ILogger<DatabaseInitializer> logger)
{
    /// <summary>
    /// Runs the schema and role scripts inside a single transaction.
    /// </summary>
    /// <returns><see langword="true"/> when initialization succeeded; otherwise <see langword="false"/>.</returns>
    public async Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var scriptPath = Path.Combine(AppContext.BaseDirectory, "Database", "init.sql");
            var sql = await File.ReadAllTextAsync(scriptPath, cancellationToken);

            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            // Serialize schema initialization and demo provisioning across application instances.
            await using var migrationLock = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(1330661705, 1)", connection, transaction);
            await migrationLock.ExecuteNonQueryAsync(cancellationToken);

            await using var initialization = new NpgsqlCommand(sql, connection, transaction);
            await initialization.ExecuteNonQueryAsync(cancellationToken);
            var roles = await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "Database", "roles.sql"), cancellationToken);
            await using var roleInitialization = new NpgsqlCommand(roles, connection, transaction);
            await roleInitialization.ExecuteNonQueryAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation("Schema gyi initialized.");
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
            if (exception is PostgresException { SqlState: "P0001" } migrationError)
                logger.LogError("Database initialization: {Detail}", migrationError.MessageText);
            return false;
        }
    }
}
