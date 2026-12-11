using Npgsql;

namespace GYI.Managers.Database;

public sealed record UserAccount(Guid Id, string Email, string PasswordHash, string Role);

public interface IUserStore
{
    Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct);
    Task<Guid?> CreateAsync(
        string firstName, string lastName, string email, string passwordHash, string role, CancellationToken ct);
}

public sealed class UserStore(NpgsqlDataSource dataSource) : IUserStore
{
    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT u.id, u.email, u.password, r.name
            FROM gyi.users u
            JOIN gyi.roles r ON r.id = u.role_id
            WHERE lower(btrim(u.email)) = lower(btrim(@email))
            """);
        command.Parameters.AddWithValue("email", email);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new UserAccount(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    public async Task<Guid?> CreateAsync(
        string firstName, string lastName, string email, string passwordHash, string role, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO gyi.users (firstname, lastname, email, password, role_id, created_at)
            SELECT @firstName, @lastName, @email, @password, r.id, CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM gyi.roles r
            WHERE lower(btrim(r.name)) = lower(@role)
            RETURNING id
            """);
        command.Parameters.AddWithValue("firstName", firstName);
        command.Parameters.AddWithValue("lastName", lastName);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("password", passwordHash);
        command.Parameters.AddWithValue("role", role);
        var result = await command.ExecuteScalarAsync(ct);
        return result is Guid id ? id : null;
    }
}
