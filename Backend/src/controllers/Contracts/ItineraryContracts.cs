using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.Controllers;

/// <summary>
/// The input for creating a draft itinerary.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="StopIds">Existing catalog stop identifiers in visit order, mutually exclusive with <paramref name="Stops"/>.</param>
/// <param name="Stops">Stop selections that may include new stops, mutually exclusive with <paramref name="StopIds"/>.</param>
/// <param name="Participation">Optional participation settings for a draft created from scratch.</param>
/// <param name="SourceItineraryId">The source of the prefilled draft. It must still be owned by the editor at save time.</param>
public sealed record CreateDraft(string? Title, ItineraryTheme? Theme, string? Description, string? GeographicArea,
    Guid[]? StopIds, DraftStopChange?[]? Stops, ParticipationInput? Participation = null, Guid? SourceItineraryId = null);

/// <summary>
/// The input for updating a private itinerary's details and stop selection.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="Stops">The stop selections in visit order.</param>
/// <param name="Participation">Optional participation settings for publication.</param>
/// <param name="ExpectedStatus">Only a form opened on a withdrawn route can change it. Older forms target drafts.</param>
public sealed record UpdateDraft(string? Title, ItineraryTheme? Theme, string? Description, string? GeographicArea,
    [Required] DraftStopChange?[] Stops, ParticipationInput? Participation = null,
    ItineraryStatus ExpectedStatus = ItineraryStatus.Pending);

/// <summary>
/// The input for replacing a draft itinerary's stop selection.
/// </summary>
/// <param name="StopIds">The catalog stop identifiers to use, in visit order.</param>
public sealed record UpdateDraftStops([Required] Guid[] StopIds);

/// <summary>
/// A proposed stop sequence for a published itinerary.
/// </summary>
public sealed record RevisePublishedItinerary([Required] DraftStopChange?[] Stops, ParticipationInput? Participation = null,
    ItineraryFields? Fields = null);

/// <summary>
/// The input for an itinerary's economic-stop participation.
/// </summary>
/// <param name="AcceptsEconomicStops">Whether the itinerary accepts stops that charge a fee.</param>
public sealed record ParticipationInput([Required] bool? AcceptsEconomicStops);

/// <summary>
/// A summary of an itinerary for list views.
/// </summary>
/// <param name="Id">The itinerary identifier.</param>
/// <param name="Title">The itinerary title.</param>
/// <param name="Status">The itinerary status.</param>
public sealed record ItinerarySummary(Guid Id, string Title, ItineraryStatus Status);

/// <summary>
/// An itinerary with its stops and the segments between them.
/// </summary>
/// <param name="Id">The itinerary identifier.</param>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme, or <see langword="null"/> when unset.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers, or <see langword="null"/> when unset.</param>
/// <param name="Status">The itinerary status.</param>
/// <param name="Stops">The itinerary's stops in visit order.</param>
/// <param name="Segments">The segments between consecutive stops.</param>
/// <param name="AcceptsEconomicStops">Whether the itinerary accepts stops that charge a fee.</param>
/// <param name="Variants">Approved optional stops for the public route.</param>
/// <param name="Proposals">Proposal history, included only in the owning editor's view.</param>
/// <param name="PublicationHistory">Publication decisions visible only to the editor.</param>
public sealed record ItineraryDetail(
    Guid Id, string Title, ItineraryTheme? Theme, string Description, string? GeographicArea,
    ItineraryStatus Status, IReadOnlyList<Stop> Stops, IReadOnlyList<Segment> Segments,
    bool AcceptsEconomicStops, IReadOnlyList<EconomicStopVariant> Variants,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EconomicStopProposal>? Proposals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PublicationDecision>? PublicationHistory = null)
{
    public IReadOnlyList<ExperiencePackage> Packages { get; init; } = [];

    // Keep moderation data out of anonymous responses, including an empty proposals array.
    internal static ItineraryDetail ForVisitor(Itinerary route, IReadOnlyList<EconomicStopVariant> variants)
    {
        var detail = From(route, variants, null);
        if (detail.Packages.Count == 0) return detail;

        // A withdrawal can commit between the catalog and variant reads on the public detail endpoint.
        var available = variants.Select(item => item.Id).ToHashSet();
        return detail with
        {
            Packages = detail.Packages.Where(offer => offer.ExperienceIds.All(available.Contains)).ToArray()
        };
    }

    internal static ItineraryDetail ForEditor(Itinerary route, IReadOnlyList<EconomicStopProposal> proposals) =>
        From(route, [], proposals, route.PublicationHistory);

    private static ItineraryDetail From(Itinerary route, IReadOnlyList<EconomicStopVariant> variants,
        IReadOnlyList<EconomicStopProposal>? proposals, IReadOnlyList<PublicationDecision>? history = null) =>
        new(route.Id, route.Title, route.Theme, route.Description, route.GeographicArea,
            route.Status, route.Stops, route.GetSegments(), route.AcceptsEconomicStops, variants, proposals, history)
        { Packages = route.Packages };
}
