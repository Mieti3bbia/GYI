using System.Net.Mail;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace GYI.Application;

public static class UserProvisioner
{
    private static readonly (string FirstName, string Email, string Role)[] DefaultUsers =
    [
        ("Editor", "editor@gyi.local", "Editor"),
        ("Operatore", "operator@gyi.local", "EconomicOperator"),
        ("Turista", "tourist@gyi.local", "Tourist")
    ];

    public static Task<int> RunDefaultUsersAsync(IUserStore users, IPasswordHasher<UserAccount> hasher)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("Run user provisioning in an interactive terminal.");
            return Task.FromResult(1);
        }

        return CreateDefaultUsersAsync(users, hasher, email =>
        {
            var password = ReadPassword($"Password per {email} (almeno 12 caratteri): ");
            var confirmation = ReadPassword("Conferma password: ");
            return password == confirmation ? password : null;
        }, Console.Out, Console.Error);
    }

    public static async Task<int> CreateDefaultUsersAsync(
        IUserStore users, IPasswordHasher<UserAccount> hasher, Func<string, string?> requestPassword,
        TextWriter output, TextWriter error)
    {
        foreach (var (firstName, email, role) in DefaultUsers)
        {
            var existing = await users.FindByEmailAsync(email, CancellationToken.None);
            if (existing is not null)
            {
                if (SecurityManager.CanonicalRole(existing.Role) != role)
                {
                    await error.WriteLineAsync($"L'email {email} esiste con un ruolo diverso da {role}.");
                    return 1;
                }
                await output.WriteLineAsync($"{email} esiste già; nessuna modifica.");
                continue;
            }

            var password = requestPassword(email);
            if (password is null || password.Length < 12 || password.Length > 1024)
            {
                await error.WriteLineAsync("Password non valida o conferma diversa.");
                return 1;
            }

            var user = new UserAccount(Guid.Empty, email, "", role);
            var hash = hasher.HashPassword(user, password);
            try
            {
                var id = await users.CreateAsync(firstName, "GYI", email, hash, role, CancellationToken.None);
                if (id is null)
                {
                    await error.WriteLineAsync($"Ruolo {role} non presente nel database.");
                    return 1;
                }
                await output.WriteLineAsync($"Utente creato: {email} ({role}).");
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                await error.WriteLineAsync($"Impossibile creare {email}: email già presente.");
                return 1;
            }
        }
        return 0;
    }

    public static async Task<int> RunAsync(IUserStore users, IPasswordHasher<UserAccount> hasher)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("Run user provisioning in an interactive terminal.");
            return 1;
        }

        var firstName = ReadField("Nome: ");
        var lastName = ReadField("Cognome: ");
        var email = ReadField("Email: ");
        var role = SecurityManager.CanonicalRole(ReadField("Ruolo (Editor/EconomicOperator/Tourist): "));
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) ||
            firstName.Length > 200 || lastName.Length > 200 ||
            email.Length > 320 || !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase) || role is null)
        {
            Console.Error.WriteLine("Dati non validi: controlla nome, cognome, email e ruolo.");
            return 1;
        }

        var password = ReadPassword("Password (almeno 12 caratteri): ");
        var confirmation = ReadPassword("Conferma password: ");
        if (password.Length < 12 || password.Length > 1024 || password != confirmation)
        {
            Console.Error.WriteLine("Password non valida o conferma diversa.");
            return 1;
        }

        var user = new UserAccount(Guid.Empty, email, "", role);
        var hash = hasher.HashPassword(user, password);
        try
        {
            var id = await users.CreateAsync(firstName, lastName, email, hash, role, CancellationToken.None);
            if (id is null)
            {
                Console.Error.WriteLine("Ruolo non presente nel database.");
                return 1;
            }
            Console.WriteLine($"Utente creato: {id}");
            return 0;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            Console.Error.WriteLine("Impossibile creare l'utente: email già presente.");
            return 1;
        }
    }

    private static string ReadField(string prompt)
    {
        Console.Write(prompt);
        return Console.ReadLine()?.Trim() ?? "";
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var value = new System.Text.StringBuilder();
        ConsoleKeyInfo key;
        while ((key = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace && value.Length > 0) value.Length--;
            else if (!char.IsControl(key.KeyChar) && value.Length < 1025) value.Append(key.KeyChar);
        }
        Console.WriteLine();
        return value.ToString();
    }
}
