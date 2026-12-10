using GYI.DataModels.Entities;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Identity;

namespace GYI.Application;

/// <summary>
/// Authenticates registered accounts and creates operator accounts.
/// </summary>
public sealed class AuthenticationManager(
    IDBService database,
    IPasswordHasher<User> passwordHasher)
{
    /// <summary>Validates an email and password against the stored password hash.</summary>
    public async Task<AuthenticatedIdentity?> AuthenticateAsync(
        string? email, string? password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var account = await database.FindUserByEmailAsync(email.Trim().ToLowerInvariant(), ct);
        if (account is null ||
            passwordHasher.VerifyHashedPassword(account.User, account.User.Password, password) ==
            PasswordVerificationResult.Failed)
        {
            return null;
        }

        return new AuthenticatedIdentity(account.User.Id, account.User.Email, account.RoleName);
    }

    /// <summary>Creates an account with the Operator role and hashes its password.</summary>
    public async Task<AuthenticatedIdentity?> RegisterOperatorAsync(
        string firstName, string lastName, string email, string password, CancellationToken ct)
    {
        var user = new User
        {
            FirstName = firstName.Trim(),
            LastName = lastName.Trim(),
            Email = email.Trim().ToLowerInvariant(),
            Password = string.Empty
        };
        user.Password = passwordHasher.HashPassword(user, password);

        var account = await database.CreateOperatorAccountAsync(user, ct);
        return account is null
            ? null
            : new AuthenticatedIdentity(account.User.Id, account.User.Email, account.RoleName);
    }
}

/// <summary>The authenticated identity returned to the session controller.</summary>
public sealed record AuthenticatedIdentity(Guid Id, string Email, string Role);
