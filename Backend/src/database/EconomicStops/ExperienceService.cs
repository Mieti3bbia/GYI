using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>One eligibility rule for browsing the catalog, saving a reference and reopening it.</summary>
internal static class ExperienceService
{
    // Closing participation affects new submissions. Approved experiences remain public on existing segments.
    internal const string Selectable = "p.status = 'approved' AND " + RouteService.SegmentExists;

    /// <summary>Eligibility is identical in an interactive plan and when reopening a shared link.</summary>
    internal static async Task<IReadOnlyList<EconomicStopVariant>> ReadPublicVariantsAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""
            SELECT {VariantColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE i.id = @id AND {CatalogService.Published} AND {Selectable}
            ORDER BY p.created_at, p.id
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var variants = new List<EconomicStopVariant>();
        while (await reader.ReadAsync(ct)) variants.Add(ReadVariant(reader));
        return variants;
    }

    /// <summary>Preserve the saved visit order. Unavailable items retain only their previously public name.</summary>
    internal static (List<Guid> Selected, List<string> Unavailable) ResolveSelection(
        IReadOnlyList<EconomicStopVariant> variants, IReadOnlyList<Guid> ids, IReadOnlyList<string> names)
    {
        var available = variants.Select(variant => variant.Id).ToHashSet();
        var selected = new List<Guid>();
        var unavailable = new List<string>();
        for (var index = 0; index < ids.Count; index++)
        {
            if (available.Contains(ids[index])) selected.Add(ids[index]);
            else unavailable.Add(names[index]);
        }
        return (selected, unavailable);
    }
}
