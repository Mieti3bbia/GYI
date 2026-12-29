using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace FYI.Managers.Database;

/// <summary>Shared Npgsql operations for queries and transaction-scoped writes.</summary>
internal static class Postgres
{
    // Commands in a workflow must run on the connection that owns the transaction and its locks.
    internal static NpgsqlCommand Command(this NpgsqlTransaction transaction, string sql) =>
        new(sql, transaction.Connection, transaction);

    /// <summary>Bind the declared PostgreSQL type even when there is no value to infer it from.</summary>
    internal static void AddNullable(this NpgsqlCommand command, string name, NpgsqlDbType type, object? value) =>
        command.Parameters.AddWithValue(name, type, value ?? DBNull.Value);

    internal static string? ReadText(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    internal static T? ReadNullable<T>(NpgsqlDataReader reader, int column) where T : struct =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<T>(column);

    /// <summary>
    /// Commit a change only on a successful domain outcome. Disposal rolls back all intermediate
    /// statements and trigger effects on rejection, exceptions and cancellation.
    /// </summary>
    internal static Task<T> WriteAsync<T>(this NpgsqlDataSource source,
        Func<NpgsqlTransaction, Task<T>> execute, Func<T, bool> saved, CancellationToken ct) =>
        // A duplicate check must see commits made while it waited for the title lock.
        source.InTransactionAsync(IsolationLevel.ReadCommitted, execute, saved, ct);

    internal static async Task<T> InTransactionAsync<T>(this NpgsqlDataSource source, IsolationLevel isolation,
        Func<NpgsqlTransaction, Task<T>> execute, Func<T, bool>? commit, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(isolation, ct);
        var result = await execute(transaction);
        if (commit is null || commit(result)) await transaction.CommitAsync(ct);
        return result;
    }

    internal static async Task<int> ExecuteScriptAsync(this NpgsqlTransaction transaction, string file,
        CancellationToken ct, params NpgsqlParameter[] parameters)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", file);
        var sql = await File.ReadAllTextAsync(path, ct);
        await using var command = transaction.Command(sql);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync(ct);
    }
}
