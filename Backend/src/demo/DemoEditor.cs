using Npgsql;

namespace FYI.Demo;

internal static class DemoEditor
{
    internal static readonly Guid Id = Guid.Parse("f0820e61-db30-478b-a0b1-8870abc7e00e");
    internal static readonly Guid SecondId = Guid.Parse("981e71da-fa50-4fa2-b74f-5736f14645a1");

    internal static async Task<bool> EnsureExistsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        const string sql = """
            WITH existing_role AS (
                SELECT id FROM fyi.roles WHERE lower(name) = 'editor' ORDER BY id LIMIT 1
            ), new_role AS (
                INSERT INTO fyi.roles (name)
                SELECT 'Editor' WHERE NOT EXISTS (SELECT 1 FROM existing_role)
                RETURNING id
            )
            INSERT INTO fyi.users (id, firstname, lastname, email, password, role_id, created_at)
            SELECT demo.id, 'Editor', demo.lastname, demo.email, '!', role.id,
                   CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM (VALUES (@id, 'Demo', 'editor-demo@gyi.invalid'),
                         (@secondId, 'Demo 2', 'editor2-demo@gyi.invalid')) AS demo(id, lastname, email)
            CROSS JOIN (SELECT id FROM existing_role UNION ALL SELECT id FROM new_role) AS role
            ON CONFLICT (id) DO UPDATE SET role_id = EXCLUDED.role_id
            WHERE users.email = EXCLUDED.email
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", Id);
        command.Parameters.AddWithValue("secondId", SecondId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 2;
    }
}
