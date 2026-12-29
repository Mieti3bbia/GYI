using System.Text.Json;
using FYI.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace tests.Controllers;

/// <summary>
/// JSON deserialization and MVC model validation for request records outside a running server.
/// </summary>
[TestClass]
public sealed class RequestContractTests
{
    /// <summary>
    /// Runs MVC validation on deserialized records to check required constructor parameters and the positive
    /// revision range.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(UpdateDraft), "{}", "Stops")]
    [DataRow(typeof(UpdateDraftStops), "{\"stopIds\":null}", "StopIds")]
    [DataRow(typeof(RevisePublishedItinerary), "{}", "Stops")]
    [DataRow(typeof(ParticipationInput), "{}", "AcceptsEconomicStops")]
    [DataRow(typeof(SegmentRankingInput), "{}", "Enabled")]
    [DataRow(typeof(SegmentRankingInput), "{\"enabled\":null}", "Enabled")]
    [DataRow(typeof(NotificationSettingsInput), "{}", "NotificationsEnabled")]
    [DataRow(typeof(RateExperience), "{}", "Score")]
    [DataRow(typeof(RateExperience), "{\"score\":null}", "Score")]
    [DataRow(typeof(RateExperience), "{\"score\":0}", "Score")]
    [DataRow(typeof(RateExperience), "{\"score\":6}", "Score")]
    [DataRow(typeof(HideComment), "{}", "Reason")]
    [DataRow(typeof(HideComment), "{\"reason\":\"  \"}", "Reason")]
    [DataRow(typeof(ActivityAreaInput), "{\"longitude\":0,\"radiusKm\":1}", "Latitude")]
    [DataRow(typeof(ActivityAreaInput), "{\"latitude\":0,\"longitude\":181,\"radiusKm\":1}", "Longitude")]
    [DataRow(typeof(ActivityAreaInput), "{\"latitude\":0,\"longitude\":0,\"radiusKm\":0}", "RadiusKm")]
    [DataRow(typeof(ReviewEconomicStop), "{}", "Approve")]
    [DataRow(typeof(ReviewEconomicStop), "{\"approve\":true,\"revision\":0}", "Revision")]
    [DataRow(typeof(ReviewEconomicStop), "{\"approve\":false,\"revision\":-1}", "Revision")]
    [DataRow(typeof(ProposeEconomicStop), "{\"revision\":0}", "Revision")]
    public void MvcValidatesRequiredAndVersionedRecordParameters(Type requestType, string json, string field)
    {
        var ctx = WebFixture.Context();
        var action = new ActionContext { HttpContext = ctx };
        var body = JsonSerializer.Deserialize(json, requestType, JsonSerializerOptions.Web);
        ctx.RequestServices.GetRequiredService<IObjectModelValidator>().Validate(action, null, "", body);
        CollectionAssert.AreEqual(new[] { field }, action.ModelState.Keys.ToArray());
        Assert.IsFalse(action.ModelState.IsValid);
    }

    /// <summary>
    /// Distinguishes explicit false from an omitted required boolean and checks the accepted version
    /// boundaries.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(ParticipationInput), "{\"acceptsEconomicStops\":false}")]
    [DataRow(typeof(ParticipationInput), "{\"acceptsEconomicStops\":true}")]
    [DataRow(typeof(SegmentRankingInput), "{\"enabled\":false}")]
    [DataRow(typeof(SegmentRankingInput), "{\"enabled\":true}")]
    [DataRow(typeof(NotificationSettingsInput), "{\"notificationsEnabled\":false}")]
    [DataRow(typeof(RateExperience), "{\"score\":1}")]
    [DataRow(typeof(RateExperience), "{\"score\":5,\"comment\":\"Ottimo\"}")]
    [DataRow(typeof(ActivityAreaInput), "{\"latitude\":-90,\"longitude\":180,\"radiusKm\":0.001}")]
    [DataRow(typeof(ReviewEconomicStop), "{\"approve\":false,\"revision\":2147483647}")]
    [DataRow(typeof(ReviewEconomicStop), "{\"approve\":true,\"revision\":null}")]
    public void FalseValuesAndValidVersionsPassModelBindingValidation(Type requestType, string json)
    {
        var ctx = WebFixture.Context();
        var action = new ActionContext { HttpContext = ctx };
        var body = JsonSerializer.Deserialize(json, requestType, JsonSerializerOptions.Web);
        ctx.RequestServices.GetRequiredService<IObjectModelValidator>().Validate(action, null, "", body);
        Assert.IsTrue(action.ModelState.IsValid);
    }

    /// <summary>
    /// Checks that malformed IDs, non-numeric fields, and overflowing versions fail during JSON
    /// deserialization.
    /// </summary>
    [TestMethod]
    [DataRow("{\"price\":\"gratis\"}")]
    [DataRow("{\"pricingType\":\"Paid\",\"price\":\"abc\"}")]
    [DataRow("{\"pricingType\":1,\"price\":25}")]
    [DataRow("{\"price\":true}")]
    [DataRow("{\"itineraryId\":\"invalid-guid\"}")]
    [DataRow("{\"revision\":2147483648}")]
    [DataRow("{\"latitude\":\"north\"}")]
    public void InvalidJsonTypesCannotBeDeserializedAsProposal(string json) =>
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<ProposeEconomicStop>(json, JsonSerializerOptions.Web));

    [TestMethod]
    [DataRow("{\"score\":2.5}")]
    [DataRow("{\"score\":\"4\"}")]
    [DataRow("{\"score\":true}")]
    [DataRow("{\"score\":3,\"comment\":1}")]
    public void RatingsRequireAnIntegerAndOptionalText(string json) =>
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<RateExperience>(json, JsonSerializerOptions.Web));
}
