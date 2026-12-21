using System.Globalization;
using System.Text.Json;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Shared stop projection for the catalog, itinerary details and newly inserted stops.</summary>
internal static class StopRows
{
    internal const string Accepted = nameof(PublicationStatusEnum.Accepted);

    // Keep this projection in the same order as ReadStop. The database stores X as longitude and Y as latitude.
    internal const string StopColumns = """
        s.id, s.name, s.description, s.coordinatey, s.coordinatex, s.municipality, s.province,
        s.source_url, s.status, s.is_fixed, s.cap, s.price, s.proposed_by, s.created_at,
        s.updated_at, s.approved_by, s.approved_at, s.cover_image_url
        """;
    internal const string ValidFixedStop = """
        s.is_fixed AND s.status = @accepted AND s.coordinatey BETWEEN -90 AND 90
        AND s.coordinatex BETWEEN -180 AND 180 AND btrim(s.name) <> '' AND btrim(s.description) <> ''
        """;

    internal static Stop ReadStop(NpgsqlDataReader reader, int offset = 0) => new()
    {
        Id = reader.GetGuid(offset),
        Name = reader.GetString(offset + 1),
        Description = reader.GetString(offset + 2),
        Latitude = reader.GetDecimal(offset + 3),
        Longitude = reader.GetDecimal(offset + 4),
        Municipality = ReadText(reader, offset + 5),
        Province = ReadText(reader, offset + 6),
        SourceUrl = ReadText(reader, offset + 7),
        Status = reader.GetString(offset + 8),
        IsFixed = reader.GetBoolean(offset + 9),
        NumericCap = reader.GetDecimal(offset + 10),
        Price = reader.GetDecimal(offset + 11),
        WeekSchedule = ReadWeekSchedule(reader, offset + 12),
        ProposedBy = ReadNullable<Guid>(reader, offset + 13),
        CreatedAt = ReadNullable<DateTime>(reader, offset + 14),
        UpdatedAt = ReadNullable<DateTime>(reader, offset + 15),
        ApprovedBy = ReadNullable<Guid>(reader, offset + 16),
        ApprovedAt = ReadNullable<DateTime>(reader, offset + 17),
        CoverImageUrl = ReadText(reader, offset + 18)
    };

    /// <summary>Inline draft stops belong to one itinerary and never enter the shared catalog.</summary>
    internal static async Task<IReadOnlyList<Stop>> ListCatalogAsync(NpgsqlDataSource dataSource, bool fixedOnly,
        CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {StopColumns} FROM fyi.stop s
            WHERE s.draft_itinerary_id IS NULL
              AND (NOT @fixedOnly OR ({ValidFixedStop}))
            ORDER BY s.province, s.municipality, s.name, s.id
            """);
        command.Parameters.AddWithValue("accepted", Accepted);
        command.Parameters.AddWithValue("fixedOnly", fixedOnly);

        await using var reader = await command.ExecuteReaderAsync(ct);
        var stops = new List<Stop>();
        while (await reader.ReadAsync(ct))
        {
            stops.Add(ReadStop(reader));
        }
        return stops;
    }

    /// <summary>A null itinerary ID creates a reusable catalog entry. Otherwise the stop belongs to one route.</summary>
    internal static async Task<Stop> InsertStopAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid? itineraryId, Guid editor,
        DraftStopDetails details, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""
            INSERT INTO fyi.stop AS s
                (id, draft_itinerary_id, name, description, coordinatex, coordinatey,
                 municipality, province, source_url, cover_image_url,
                 status, is_fixed, cap, price, proposed_by, approved_by, created_at, approved_at)
            VALUES (@stopId, @id, @name, @description, @longitude, @latitude,
                    @municipality, @province, @sourceUrl, @coverImageUrl,
                    @accepted, true, @cap, @price, @editor, @editor,
                    CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC')
            RETURNING {StopColumns}
            """, connection, transaction);
        command.Parameters.AddWithValue("stopId", Guid.NewGuid());
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)itineraryId ?? DBNull.Value);
        command.Parameters.AddWithValue("name", details.Name!.Trim());
        command.Parameters.AddWithValue("description", details.Description!.Trim());
        command.Parameters.AddWithValue("longitude", details.Longitude!.Value);
        command.Parameters.AddWithValue("latitude", details.Latitude!.Value);
        command.Parameters.AddWithValue("cap", decimal.Parse(details.Cap!, CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("price", details.Price!.Value);
        command.Parameters.AddWithValue("WeekSchedule", details.WeekSchedule);
        command.Parameters.AddWithValue("municipality", details.Municipality!.Trim());
        command.Parameters.AddWithValue("province", details.Province!.Trim());
        command.Parameters.AddWithValue("sourceUrl", NpgsqlDbType.Varchar,
            OptionalUrl(details.SourceUrl));
        command.Parameters.AddWithValue("coverImageUrl", NpgsqlDbType.Varchar,
            OptionalUrl(details.CoverImageUrl));
        command.Parameters.AddWithValue("accepted", Accepted);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return ReadStop(reader);
    }

    // Private Methods


    private static object OptionalUrl(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    
    /// <summary>Private method containing the implementation to read a the 'WeekSchedule' read and deserialization</summary>
    private static Dictionary<DayOfWeek, Stop.TimeLapse>? ReadWeekSchedule(
        NpgsqlDataReader reader,
        int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;  // Stop constructor initialize a default populated Dictionary if 'null' value is provided
        }

        var json = reader.GetString(ordinal);

        return JsonSerializer.Deserialize<Dictionary<DayOfWeek, Stop.TimeLapse>>(json)
            ?? null;
    }
}
