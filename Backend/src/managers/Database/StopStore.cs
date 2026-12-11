using Npgsql;

namespace GYI.Managers.Database;

public sealed record StopInput(string? Name, string? Description, decimal? Latitude, decimal? Longitude);
public sealed record FixedStop(Guid Id, string Name, string Description, decimal Latitude, decimal Longitude);

public interface IStopStore
{
    Task<IReadOnlyList<FixedStop>?> ListAsync(Guid editor, Guid itinerary, CancellationToken ct);
    Task<FixedStop?> CreateAsync(Guid editor, Guid itinerary, StopInput input, CancellationToken ct);
    Task<FixedStop?> UpdateAsync(Guid editor, Guid itinerary, Guid stop, StopInput input, CancellationToken ct);
}

public sealed class StopStore(NpgsqlDataSource dataSource) : IStopStore
{
    public async Task<IReadOnlyList<FixedStop>?> ListAsync(Guid editor, Guid itinerary, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT s.id, s.name, s.description, s.latitude, s.longitude
            FROM gyi.itinerary i
            LEFT JOIN gyi.itinerary_fixed_stop s ON s.itinerary_id = i.id
            WHERE i.id = @itinerary AND i.created_by = @editor AND i.status = 'pending'
            ORDER BY s.created_at, s.id
            """);
        command.Parameters.AddWithValue("itinerary", itinerary);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var stops = new List<FixedStop>();
        do
        {
            if (!reader.IsDBNull(0)) stops.Add(ReadStop(reader));
        } while (await reader.ReadAsync(ct));
        return stops;
    }

    public async Task<FixedStop?> CreateAsync(Guid editor, Guid itinerary, StopInput input, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO gyi.itinerary_fixed_stop (itinerary_id, name, description, latitude, longitude)
            SELECT i.id, @name, @description, @latitude, @longitude
            FROM gyi.itinerary i
            WHERE i.id = @itinerary AND i.created_by = @editor AND i.status = 'pending'
            RETURNING id, name, description, latitude, longitude
            """);
        AddParameters(command, editor, itinerary, input);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadStop(reader) : null;
    }

    public async Task<FixedStop?> UpdateAsync(
        Guid editor, Guid itinerary, Guid stop, StopInput input, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE gyi.itinerary_fixed_stop s
            SET name = @name, description = @description, latitude = @latitude, longitude = @longitude,
                updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM gyi.itinerary i
            WHERE s.id = @stop AND s.itinerary_id = i.id AND i.id = @itinerary
                AND i.created_by = @editor AND i.status = 'pending'
            RETURNING s.id, s.name, s.description, s.latitude, s.longitude
            """);
        AddParameters(command, editor, itinerary, input);
        command.Parameters.AddWithValue("stop", stop);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadStop(reader) : null;
    }

    private static void AddParameters(NpgsqlCommand command, Guid editor, Guid itinerary, StopInput input)
    {
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("itinerary", itinerary);
        command.Parameters.AddWithValue("name", input.Name!.Trim());
        command.Parameters.AddWithValue("description", input.Description!.Trim());
        command.Parameters.AddWithValue("latitude", input.Latitude!.Value);
        command.Parameters.AddWithValue("longitude", input.Longitude!.Value);
    }

    private static FixedStop ReadStop(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3), reader.GetDecimal(4));
}
