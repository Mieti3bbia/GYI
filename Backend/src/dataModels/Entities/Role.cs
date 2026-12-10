namespace GYI.DataModels.Entities;

/// <summary>
/// A user role stored in <c>fyi.roles</c>.
/// </summary>
public sealed class Role
{
    /// <summary>The role's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The role's display name.</summary>
    public required string Name { get; set; }
}
