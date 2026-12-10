namespace GYI.DataModels.Entities;

/// <summary>
/// An application user stored in <c>fyi.users</c>.
/// </summary>
public sealed class User
{
    /// <summary>The user's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The user's given name.</summary>
    public required string FirstName { get; set; }

    /// <summary>The user's family name.</summary>
    public required string LastName { get; set; }

    /// <summary>The user's unique email address.</summary>
    public required string Email { get; set; }

    /// <summary>A hash of the user's password. Never return this value to clients.</summary>
    public required string Password { get; set; }

    /// <summary>The identifier of the user's role.</summary>
    public Guid RoleId { get; set; }

    /// <summary>When the user was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the user was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }
}
