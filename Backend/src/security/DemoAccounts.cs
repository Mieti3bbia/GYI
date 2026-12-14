using FYI.Application;

namespace FYI.Demo;

/// <summary>One development identity shared by sign-in and database provisioning.</summary>
internal sealed record DemoAccount(Guid Id, string Username, string PasswordSetting, string Role,
    string FirstName, string LastName, string Email);

internal static class DemoAccounts
{
    // Seed stops are always attributed to the primary editor.
    internal static readonly DemoAccount Editor = new(
        Guid.Parse("f0820e61-db30-478b-a0b1-8870abc7e00e"), "editor", "Demo:EditorPassword",
        SecurityManager.EditorRole, "Editor", "Demo", "editor-demo@gyi.invalid");

    internal static IReadOnlyList<DemoAccount> All { get; } =
    [
        Editor,
        new(Guid.Parse("981e71da-fa50-4fa2-b74f-5736f14645a1"), "editor2", "Demo:Editor2Password",
            SecurityManager.EditorRole, "Editor", "Demo 2", "editor2-demo@gyi.invalid"),
        new(Guid.Parse("a2cca7ee-b6ae-447a-b250-881fea990ffc"), "economicoperator", "Demo:OperatorPassword",
            SecurityManager.OperatorRole, "Operatore", "Demo", "economicoperator-demo@gyi.invalid"),
        new(Guid.Parse("83a9ba4a-b8a4-4156-9d49-a1a225baab04"), "economicoperator2", "Demo:Operator2Password",
            SecurityManager.OperatorRole, "Operatore", "Demo 2", "economicoperator2-demo@gyi.invalid")
    ];
}
