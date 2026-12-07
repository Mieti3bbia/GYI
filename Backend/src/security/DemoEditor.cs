using Npgsql;

namespace FYI.Demo;

/// <summary>Defines the stable user IDs and database rows used by the development accounts.</summary>
internal static class DemoEditor
{
    /// <summary>The primary demo editor's user ID.</summary>
    internal static readonly Guid Id = Guid.Parse("f0820e61-db30-478b-a0b1-8870abc7e00e");
    /// <summary>The second editor's user ID for independent ownership.</summary>
    internal static readonly Guid SecondId = Guid.Parse("981e71da-fa50-4fa2-b74f-5736f14645a1");
    /// <summary>The demo economic operator's user ID.</summary>
    internal static readonly Guid OperatorId = Guid.Parse("a2cca7ee-b6ae-447a-b250-881fea990ffc");
    /// <summary>The second operator's user ID for independent proposal ownership.</summary>
    internal static readonly Guid SecondOperatorId = Guid.Parse("83a9ba4a-b8a4-4156-9d49-a1a225baab04");

    /// <summary>Reuses or creates the development roles and provisions their four stable demo users.</summary>
    /// <param name="connection">The open schema-initialization connection.</param>
    /// <param name="transaction">The transaction that serializes initialization across application instances.</param>
    /// <param name="cancellationToken">Cancels the provisioning command.</param>
    /// <returns>Whether all four reserved IDs match their expected demo users.</returns>
    internal static async Task<bool> EnsureExistsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        const string sql = """
            WITH requested_roles(name) AS (VALUES ('Editor'), ('EconomicOperator')),
            existing_roles AS (
                SELECT DISTINCT ON (lower(name)) id, name FROM fyi.roles
                WHERE lower(name) IN ('editor', 'economicoperator') ORDER BY lower(name), id
            ), new_roles AS (
                INSERT INTO fyi.roles (name)
                SELECT requested.name FROM requested_roles requested
                WHERE NOT EXISTS (SELECT 1 FROM existing_roles WHERE lower(name) = lower(requested.name))
                RETURNING id, name
            )
            INSERT INTO fyi.users (id, firstname, lastname, email, password, role_id, created_at)
            SELECT demo.id, demo.firstname, demo.lastname, demo.email, '!', role.id,
                   CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM (VALUES (@id, 'Editor', 'Demo', 'editor-demo@gyi.invalid', 'editor'),
                         (@secondId, 'Editor', 'Demo 2', 'editor2-demo@gyi.invalid', 'editor'),
                         (@operatorId, 'Operatore', 'Demo', 'economicoperator-demo@gyi.invalid', 'economicoperator'),
                         (@secondOperatorId, 'Operatore', 'Demo 2', 'economicoperator2-demo@gyi.invalid', 'economicoperator'))
                 AS demo(id, firstname, lastname, email, role_name)
            JOIN (SELECT id, name FROM existing_roles UNION ALL SELECT id, name FROM new_roles) AS role
              ON lower(role.name) = demo.role_name
            ON CONFLICT (id) DO UPDATE SET role_id = EXCLUDED.role_id
            WHERE users.email = EXCLUDED.email
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", Id);
        command.Parameters.AddWithValue("secondId", SecondId);
        command.Parameters.AddWithValue("operatorId", OperatorId);
        command.Parameters.AddWithValue("secondOperatorId", SecondOperatorId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 4;
    }
}
