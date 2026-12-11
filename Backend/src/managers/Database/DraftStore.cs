using Npgsql;

namespace GYI.Managers.Database;

public sealed record DraftInput(string? Title, string? Theme, string? Description, string? GeographicArea);
public sealed record DraftSummary(Guid Id, string Title, string Status);
public sealed record DraftDetail(
    Guid Id, string Title, string? Theme, string Description, string? GeographicArea, string Status);

public sealed class DraftStore(NpgsqlDataSource dataSource)
{
    public async Task<DraftSummary?> CreateAsync(Guid editor, DraftInput input, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        await using var command = dataSource.CreateCommand("""
            INSERT INTO gyi.itinerary
                (id, title, theme, description, geographic_area, status, is_customizable, created_by, created_at)
            VALUES (@id, @title, @theme, @description, @area, 'pending', false, @editor,
                    CURRENT_TIMESTAMP AT TIME ZONE 'UTC')
            ON CONFLICT (title) DO NOTHING
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("title", input.Title!);
        command.Parameters.AddWithValue("theme", input.Theme!);
        command.Parameters.AddWithValue("description", input.Description!);
        command.Parameters.AddWithValue("area", input.GeographicArea!);
        command.Parameters.AddWithValue("editor", editor);
        return await command.ExecuteNonQueryAsync(ct) == 1
            ? new DraftSummary(id, input.Title!, "pending")
            : null;
    }

    public async Task<IReadOnlyList<DraftSummary>> ListAsync(Guid editor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, title, status FROM gyi.itinerary
            WHERE created_by = @editor AND status = 'pending'
            ORDER BY created_at DESC NULLS LAST, id
            """);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var drafts = new List<DraftSummary>();
        while (await reader.ReadAsync(ct))
            drafts.Add(new DraftSummary(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
        return drafts;
    }

    public async Task<DraftDetail?> GetAsync(Guid editor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id, title, theme, description, geographic_area, status FROM gyi.itinerary
            WHERE id = @id AND created_by = @editor AND status = 'pending'
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new DraftDetail(reader.GetGuid(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5))
            : null;
    }
}
