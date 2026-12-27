using FYI.Application;
using FYI.Managers.Database;
using Npgsql;

namespace FYI.Demo;

/// <summary>One development identity shared by sign-in and database provisioning.</summary>
internal sealed record DemoAccount(Guid Id, string Username, string PasswordSetting, string Role,
    string FirstName, string LastName, string Email);

/// <summary>Local demo identities used for both session authentication and database provisioning.</summary>
internal static class DemoEditor
{
    // Expose the routes, seed their accounts and allow login in the same local environments.
    internal static bool IsEnabled(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Docker");

    internal static readonly Guid Id = Guid.Parse("f0820e61-db30-478b-a0b1-8870abc7e00e");
    private static readonly Guid SecondId = Guid.Parse("981e71da-fa50-4fa2-b74f-5736f14645a1");
    private static readonly Guid OperatorId = Guid.Parse("a2cca7ee-b6ae-447a-b250-881fea990ffc");
    private static readonly Guid SecondOperatorId = Guid.Parse("83a9ba4a-b8a4-4156-9d49-a1a225baab04");

    internal static IReadOnlyList<DemoAccount> Accounts { get; } =
    [
        new(Id, "editor", "Demo:EditorPassword",
            SecurityManager.EditorRole, "Editor", "Demo", "editor-demo@gyi.invalid"),
        new(SecondId, "editor2", "Demo:Editor2Password",
            SecurityManager.EditorRole, "Editor", "Demo 2", "editor2-demo@gyi.invalid"),
        new(OperatorId, "economicoperator", "Demo:OperatorPassword",
            SecurityManager.OperatorRole, "Operatore", "Demo", "economicoperator-demo@gyi.invalid"),
        new(SecondOperatorId, "economicoperator2", "Demo:Operator2Password",
            SecurityManager.OperatorRole, "Operatore", "Demo 2", "economicoperator2-demo@gyi.invalid")
    ];

    /// <summary>Provision all roles and accounts atomically. A conflicting reserved ID fails startup.</summary>
    internal static async Task<bool> EnsureExistsAsync(NpgsqlTransaction transaction, CancellationToken ct)
    {
        var count = await transaction.ExecuteScriptAsync("seed-accounts.sql", ct,
            new NpgsqlParameter("ids", Accounts.Select(user => user.Id).ToArray()),
            new NpgsqlParameter("first_names", Accounts.Select(user => user.FirstName).ToArray()),
            new NpgsqlParameter("last_names", Accounts.Select(user => user.LastName).ToArray()),
            new NpgsqlParameter("emails", Accounts.Select(user => user.Email).ToArray()),
            new NpgsqlParameter("roles", Accounts.Select(user => user.Role).ToArray()));
        return count == Accounts.Count;
    }
}
