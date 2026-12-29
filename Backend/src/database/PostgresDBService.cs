using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Reads catalog and route data and owns the transaction boundary for each editorial operation.</summary>
public sealed class PostgresDBService(NpgsqlDataSource dataSource) : IItineraryStore
{
    /// <inheritdoc />
    public async Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        try
        {
            return await StopRows.InsertStopAsync(connection, null, null, editor, details, ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Stop>> GetStopsAsync(bool fixedOnly, CancellationToken ct) =>
        StopRows.ListCatalogAsync(dataSource, fixedOnly, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ItineraryListing>> GetItinerariesAsync(
        Guid? editor, CancellationToken ct, string? query = null, string? theme = null) =>
        CatalogService.ListAsync(dataSource, editor, query, theme, ct);

    /// <inheritdoc />
    public async Task<Itinerary?> GetItineraryAsync(Guid? editor, Guid id, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await CatalogService.ReadDetailAsync(connection, null, editor, id, ct);
    }

    /// <inheritdoc />
    public Task<(ItineraryWriteResult Result, Guid Id)> CreateItineraryAsync(Guid editor,
        ItineraryFields fields, DraftStopChange[] stops, bool acceptsEconomicStops, CancellationToken ct) =>
        SaveNewDraftAsync(editor, fields, stops, acceptsEconomicStops, sourceId: null, ct);

    /// <inheritdoc />
    public Task<(ItineraryWriteResult Result, Guid Id)> DuplicateItineraryAsync(Guid editor, Guid sourceId,
        ItineraryFields fields, DraftStopChange[] stops, CancellationToken ct) =>
        SaveNewDraftAsync(editor, fields, stops, acceptsEconomicStops: false, sourceId, ct);

    private async Task<(ItineraryWriteResult Result, Guid Id)> SaveNewDraftAsync(Guid editor,
        ItineraryFields fields, DraftStopChange[] stops, bool acceptsEconomicStops, Guid? sourceId, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var result = await WriteRouteAsync(editor, id, stops,
            service => service.CreateAsync(fields, stops, acceptsEconomicStops, sourceId, ct), ct);
        return (result, result == ItineraryWriteResult.Saved ? id : Guid.Empty);
    }

    /// <inheritdoc />
    public Task<ItineraryWriteResult> UpdatePrivateAsync(Guid editor, Guid id, ItineraryStatus expectedStatus,
        DraftStopChange[] stops, ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct) =>
        WriteRouteAsync(editor, id, stops,
            service => service.UpdatePrivateAsync(expectedStatus, stops, fields, acceptsEconomicStops, ct), ct);

    /// <inheritdoc />
    public Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct) =>
        WriteRouteAsync(editor, id, stops,
            service => service.ReviseAsync(stops, fields, acceptsEconomicStops, ct), ct);

    /// <inheritdoc />
    public Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        WriteAsync(editor, id, service => service.PublishAsync(republish: false, ct), ct);

    /// <inheritdoc />
    public Task<ItineraryWriteResult> WithdrawItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        WriteAsync(editor, id, service => service.WithdrawAsync(ct), ct);

    /// <inheritdoc />
    public Task<ItineraryWriteResult> RepublishItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        WriteAsync(editor, id, service => service.PublishAsync(republish: true, ct), ct);

    /// <inheritdoc />
    public Task<bool> UpdateParticipationAsync(Guid editor, Guid id, bool accepts, CancellationToken ct) =>
        ItineraryService.UpdateParticipationAsync(dataSource, editor, id, accepts, ct);

    /// <inheritdoc />
    public Task<ItineraryWriteResult> SetRankingAsync(Guid editor, Guid id, Guid departure, Guid arrival,
        bool enabled, CancellationToken ct) =>
        WriteAsync(editor, id, service => service.SetRankingAsync(departure, arrival, enabled, ct), ct);

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken ct)
    {
        try
        {
            return await WriteAsync(editor, id, service => service.DeleteAsync(ct), ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return ItineraryWriteResult.HasDependencies;
        }
    }

    // Reject duplicate IDs before opening a transaction. Private stop equivalence still needs the database.
    private Task<ItineraryWriteResult> WriteRouteAsync(Guid editor, Guid id, DraftStopChange[] stops,
        Func<ItineraryService, Task<ItineraryWriteResult>> change, CancellationToken ct) =>
        RouteIdentity.HasDuplicateStopIds(stops)
            ? Task.FromResult(ItineraryWriteResult.DuplicateStops)
            : WriteAsync(editor, id, change, ct);

    private Task<ItineraryWriteResult> WriteAsync(Guid editor, Guid id,
        Func<ItineraryService, Task<ItineraryWriteResult>> change, CancellationToken ct) =>
        dataSource.WriteAsync(tx => change(new ItineraryService(tx, editor, id)),
            result => result == ItineraryWriteResult.Saved, ct);
}
