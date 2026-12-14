using Npgsql;
using FYI.Demo;
using GYI.src.enumerations;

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
            await InitializeItineraryThemesAsync(connection, transaction, cancellationToken);

            if (environment.IsDevelopment())
            {
                if (!await DemoEditor.EnsureExistsAsync(connection, transaction, cancellationToken))
                {
                    logger.LogError("A demo account UUID is already assigned to a different user.");
                    return false;
                }

                if (configuration.GetValue<bool>("Demo:SeedStops"))
                {
                    var seed = await File.ReadAllTextAsync(
                        Path.Combine(AppContext.BaseDirectory, "Database", "seed-marche.sql"), cancellationToken);
                    await using var catalog = new NpgsqlCommand(seed, connection, transaction);
                    catalog.Parameters.AddWithValue("editor", DemoEditor.Id);
                    await catalog.ExecuteNonQueryAsync(cancellationToken);
                }
            }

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

    // Keep the original text when migrating old routes. Unknown labels need a choice by the editor.
    private static async Task InitializeItineraryThemesAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO fyi.itinerary_theme(name)
            SELECT unnest(@themes::text[]) ON CONFLICT DO NOTHING;

            UPDATE fyi.itinerary i
            SET legacy_theme = coalesce(i.legacy_theme, i.theme),
                theme = (SELECT name FROM fyi.itinerary_theme WHERE lower(name) = lower(btrim(i.theme)))
            WHERE i.theme IS NOT NULL AND i.theme <> ALL(@themes);

            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint
                    WHERE conrelid = 'fyi.itinerary'::regclass AND conname = 'itinerary_theme_valid'
                ) THEN
                    ALTER TABLE fyi.itinerary ADD CONSTRAINT itinerary_theme_valid
                        FOREIGN KEY (theme) REFERENCES fyi.itinerary_theme(name);
                END IF;
            END $$;
            """, connection, transaction);
        command.Parameters.AddWithValue("themes", ItineraryThemes.Labels.ToArray());
        await command.ExecuteNonQueryAsync(ct);
    }
}
