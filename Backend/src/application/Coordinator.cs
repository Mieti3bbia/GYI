using GYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using GYI.src.factories;
using StopEntity = GYI.DataModels.Entities.Stop;
using ProposalHistoryEntry = GYI.src.dataModels.ProposalHistoryEntry;

namespace GYI.Application;

/// <summary>
/// Orchestrates itinerary and stop use cases, authorizing the acting editor and translating
/// persistence results into domain models.
/// </summary>
public sealed class Coordinator(SecurityManager security, ItineraryFactory factory, DBManager database)
{
    private const double EarthRadiusKm = 6371.0088;

    /// <summary>
    /// Creates a fixed catalog stop proposed by the acting editor.
    /// </summary>
    /// <returns>The new stop, or <see langword="null"/> when a catalog stop with the same name,
    /// coordinates, or source URL already exists.</returns>
    public async Task<Stop?> CreateCatalogStopAsync(DraftStopDetails details, CancellationToken ct)
    {
        var stop = await database.CreateCatalogStopAsync(security.AuthorizeEditor(), details, ct);
        return stop is null ? null : factory.CreateNewStop(stop);
    }

    /// <summary>Returns the acting operator's proposals, including withdrawn ones.</summary>
    public async Task<IReadOnlyList<Stop>> GetOperatorProposalsAsync(CancellationToken ct)
    {
        var proposals = await database.GetOperatorProposalsAsync(security.AuthorizeOperator(), ct);
        return proposals.Select(factory.CreateNewStop).ToArray();
    }

    /// <summary>Creates a pending experience proposal for the acting operator.</summary>
    public async Task<Stop?> CreateOperatorProposalAsync(DraftStopDetails details, CancellationToken ct)
    {
        var proposal = await database.CreateOperatorProposalAsync(security.AuthorizeOperator(), details, ct);
        return proposal is null ? null : factory.CreateNewStop(proposal);
    }

    /// <summary>Updates an operator-owned proposal.</summary>
    public Task<bool> UpdateOperatorProposalAsync(Guid id, DraftStopDetails details, CancellationToken ct) =>
        database.UpdateOperatorProposalAsync(security.AuthorizeOperator(), id, details, ct);

    /// <summary>Withdraws an operator-owned proposal.</summary>
    public Task<bool> WithdrawOperatorProposalAsync(Guid id, CancellationToken ct) =>
        database.WithdrawOperatorProposalAsync(security.AuthorizeOperator(), id, ct);

    /// <summary>Approves a pending operator proposal as the acting editor.</summary>
    public Task<bool> ApproveOperatorProposalAsync(Guid id, CancellationToken ct) =>
        database.ApproveOperatorProposalAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>Returns an operator's proposal history, or null when it is not owned by them.</summary>
    public Task<IReadOnlyList<ProposalHistoryEntry>?> GetOperatorProposalHistoryAsync(Guid id, CancellationToken ct) =>
        database.GetOperatorProposalHistoryAsync(security.AuthorizeOperator(), id, ct);

    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary.
    /// </summary>
    public async Task<IReadOnlyList<Stop>> GetStopsAsync(CancellationToken ct)
    {
        security.AuthorizeEditor();
        var stops = await database.GetStopsAsync(ct);
        return stops.Select(factory.CreateNewStop).ToArray();
    }

    /// <summary>
    /// Returns the fixed, accepted catalog stops that can be added to an itinerary.
    /// </summary>
    public async Task<IReadOnlyList<Stop>> GetFixedStopsAsync(CancellationToken ct)
    {
        security.AuthorizeEditor();
        var stops = await database.GetFixedStopsAsync(null, ct);
        return stops.Select(factory.CreateNewStop).ToArray();
    }

    /// <summary>
    /// Returns the acting editor's pending and confirmed itineraries.
    /// </summary>
    public Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetItinerariesAsync(
        CancellationToken ct) => database.GetItinerariesAsync(security.AuthorizeEditor(), ct);

    /// <summary>
    /// Returns every confirmed itinerary for anonymous access.
    /// </summary>
    public Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetPublicItinerariesAsync(
        CancellationToken ct) => database.GetItinerariesAsync(null, ct);

    /// <summary>
    /// Finds open-participation itineraries with at least one route segment within the given radius.
    /// </summary>
    public async Task<IReadOnlyList<ItineraryOpportunity>> FindOpportunitiesAsync(
        double latitude, double longitude, double radiusKm, CancellationToken ct)
    {
        var candidates = await database.GetParticipationItinerariesAsync(ct);
        return candidates.Select(itinerary =>
        {
            var matchingSegments = itinerary.Stops
                .Zip(itinerary.Stops.Skip(1), (departure, arrival) => (departure, arrival))
                .Select((pair, index) => (pair.departure, pair.arrival, order: index + 1))
                .Where(segment => DistanceToSegmentKm(
                    latitude, longitude, segment.departure, segment.arrival) <= radiusKm)
                .Select(segment => new OpportunitySegment(
                    segment.order,
                    segment.departure.Name,
                    segment.departure.Municipality,
                    segment.arrival.Name,
                    segment.arrival.Municipality))
                .ToArray();

            return matchingSegments.Length == 0
                ? null
                : new ItineraryOpportunity(itinerary.Metadata.Id, itinerary.Metadata.Title, matchingSegments);
        })
        .Where(opportunity => opportunity is not null)
        .Select(opportunity => opportunity!)
        .ToArray();
    }

    /// <summary>
    /// Publishes a draft itinerary owned by the acting editor.
    /// </summary>
    public Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid id, CancellationToken ct) =>
        database.ConfirmItineraryAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>
    /// Updates whether a confirmed itinerary accepts economic stops and its average trip price.
    /// </summary>
    /// <returns><see langword="true"/> when the itinerary was updated; otherwise <see langword="false"/>.</returns>
    public Task<bool> UpdateParticipationAsync(Guid id, bool accepts, decimal? price, CancellationToken ct) =>
        database.UpdateParticipationAsync(security.AuthorizeEditor(), id, accepts, price, ct);

    /// <summary>
    /// Loads an itinerary visible to the acting editor.
    /// </summary>
    /// <returns>The itinerary, or <see langword="null"/> when it is missing or not owned by the editor.</returns>
    public Task<Itinerary?> RetrieveItineraryAsync(Guid id, CancellationToken ct) =>
        RetrieveItineraryAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>
    /// Loads one confirmed itinerary for anonymous access.
    /// </summary>
    /// <returns>The itinerary, or <see langword="null"/> when it is missing or not confirmed.</returns>
    public Task<Itinerary?> RetrievePublicItineraryAsync(Guid id, CancellationToken ct) =>
        RetrieveItineraryAsync(null, id, ct);

    private async Task<Itinerary?> RetrieveItineraryAsync(Guid? editor, Guid id, CancellationToken ct)
    {
        var result = await database.RetrieveItineraryAsync(editor, id, ct);
        return result is null ? null : factory.RestoreItinerary(result.Metadata, result.Stops);
    }

    /// <summary>
    /// Creates a pending draft itinerary for the acting editor.
    /// </summary>
    /// <returns>The new itinerary, or <see langword="null"/> when the title is already in use.</returns>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<Itinerary?> CreateItineraryAsync(DraftChanges changes, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(ExistingIds(changes.Stops));
        var itinerary = factory.CreateNewItinerary(editor, changes.Title, changes.Theme,
            changes.Description, changes.GeographicArea, []);
        var result = await database.SaveItineraryAsync(itinerary, changes.Stops, ct);
        EnsureStopsAvailable(result);
        return result == ItineraryWriteResult.Saved ? itinerary : null;
    }

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <returns><see langword="true"/> when the selection was updated; otherwise <see langword="false"/>.</returns>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<bool> UpdateItineraryStopsAsync(Guid id, Guid[] stopIds, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(stopIds);
        var result = await database.UpdateItineraryStopsAsync(editor, id, stopIds, ct);
        EnsureStopsAvailable(result);
        return result == ItineraryWriteResult.Saved;
    }

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<ItineraryWriteResult> UpdateItineraryAsync(Guid id, DraftChanges changes, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(ExistingIds(changes.Stops));
        var result = await database.UpdateItineraryAsync(editor, id, changes, ct);
        EnsureStopsAvailable(result);
        return result;
    }

    private static Guid[] ExistingIds(DraftStopChange[] stops) =>
        stops.Where(stop => stop.StopId.HasValue).Select(stop => stop.StopId!.Value).ToArray();

    private static void ValidateDistinctStops(Guid[] ids)
    {
        if (ids.Distinct().Count() != ids.Length)
        {
            throw new StopSelectionException("Scegli tappe fisse distinte.");
        }
    }

    private static void EnsureStopsAvailable(ItineraryWriteResult result)
    {
        if (result == ItineraryWriteResult.UnavailableStops)
        {
            throw new StopSelectionException("Una o più tappe fisse non sono disponibili.");
        }
        if (result == ItineraryWriteResult.DuplicateStops)
        {
            throw new StopSelectionException("Scegli tappe fisse distinte.");
        }
    }

    // Stops are points, so each route leg is approximated by the shorter great-circle arc between them.
    private static double DistanceToSegmentKm(
        double latitude, double longitude, StopEntity departure, StopEntity arrival)
    {
        var startLatitude = (double)departure.CoordinateY;
        var startLongitude = (double)departure.CoordinateX;
        var endLatitude = (double)arrival.CoordinateY;
        var endLongitude = (double)arrival.CoordinateX;
        if (!IsValidPosition(latitude, longitude) ||
            !IsValidPosition(startLatitude, startLongitude) ||
            !IsValidPosition(endLatitude, endLongitude))
        {
            return double.PositiveInfinity;
        }

        var startToEnd = AngularDistance(startLatitude, startLongitude, endLatitude, endLongitude);
        var startToCenter = AngularDistance(startLatitude, startLongitude, latitude, longitude);
        if (startToEnd < 1e-12)
        {
            return startToCenter * EarthRadiusKm;
        }

        var startBearingToEnd = InitialBearing(startLatitude, startLongitude, endLatitude, endLongitude);
        var startBearingToCenter = InitialBearing(startLatitude, startLongitude, latitude, longitude);
        var bearingDifference = startBearingToCenter - startBearingToEnd;
        var crossTrack = Math.Asin(Math.Clamp(
            Math.Sin(startToCenter) * Math.Sin(bearingDifference), -1, 1));
        var alongTrack = Math.Atan2(
            Math.Sin(startToCenter) * Math.Cos(bearingDifference),
            Math.Cos(startToCenter));
        if (alongTrack < 0 || alongTrack > startToEnd)
        {
            var endToCenter = AngularDistance(endLatitude, endLongitude, latitude, longitude);
            return Math.Min(startToCenter, endToCenter) * EarthRadiusKm;
        }

        return Math.Abs(crossTrack) * EarthRadiusKm;
    }

    private static bool IsValidPosition(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) &&
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    private static double AngularDistance(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var latitudeDelta = ToRadians(latitude2 - latitude1);
        var longitudeDelta = ToRadians(longitude2 - longitude1);
        var haversine = Math.Clamp(
            Math.Pow(Math.Sin(latitudeDelta / 2), 2) +
            Math.Cos(ToRadians(latitude1)) * Math.Cos(ToRadians(latitude2)) *
            Math.Pow(Math.Sin(longitudeDelta / 2), 2),
            0, 1);
        return 2 * Math.Atan2(Math.Sqrt(haversine), Math.Sqrt(1 - haversine));
    }

    private static double InitialBearing(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var firstLatitude = ToRadians(latitude1);
        var secondLatitude = ToRadians(latitude2);
        var longitudeDelta = ToRadians(longitude2 - longitude1);
        return Math.Atan2(
            Math.Sin(longitudeDelta) * Math.Cos(secondLatitude),
            Math.Cos(firstLatitude) * Math.Sin(secondLatitude) -
            Math.Sin(firstLatitude) * Math.Cos(secondLatitude) * Math.Cos(longitudeDelta));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}

/// <summary>
/// Thrown when an itinerary's stop selection breaks a domain rule, such as duplicate or
/// unavailable fixed stops.
/// </summary>
public sealed class StopSelectionException(string message) : Exception(message);
