using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;

namespace tests.Models;

/// <summary>
/// Fixed-stop eligibility, postal code formatting, and serialization of catalog metadata.
/// </summary>
[TestClass]
public sealed class StopTests
{
    /// <summary>
    /// Varies status casing, fixedness, coordinates, and required text to exercise the exact add-to-itinerary
    /// predicate.
    /// </summary>
    [TestMethod]
    [DataRow(true, "Accepted", 90, 180, "Museo", "Visita", true)]
    [DataRow(true, "Accepted", -90, -180, "Museo", "Visita", true)]
    [DataRow(false, "Accepted", 0, 0, "Museo", "Visita", false)]
    [DataRow(true, "Proposed", 0, 0, "Museo", "Visita", false)]
    [DataRow(true, "accepted", 0, 0, "Museo", "Visita", false)]
    [DataRow(true, "Accepted", 91, 0, "Museo", "Visita", false)]
    [DataRow(true, "Accepted", 0, -181, "Museo", "Visita", false)]
    [DataRow(true, "Accepted", 0, 0, " ", "Visita", false)]
    [DataRow(true, "Accepted", 0, 0, "Museo", "", false)]
    public void OnlyValidAcceptedFixedStopsCanJoinARoute(
        bool isFixed, string status, int latitude, int longitude, string name, string description, bool expected)
    {
        var stop = TestSampleFactory.CreateSampleStop();
        stop.IsFixed = isFixed;
        stop.Status = status;
        stop.Latitude = latitude;
        stop.Longitude = longitude;
        stop.Name = name;
        stop.Description = description;
        Assert.AreEqual(expected, stop.CanAddToItinerary);
    }

    /// <summary>
    /// Compares both model serialization paths with the complete catalog JSON shape, including audit data and
    /// the computed eligibility field.
    /// </summary>
    [TestMethod]
    public void SerializesTheCatalogStopContract()
    {
        var stop = TestSampleFactory.CreateSampleStop();
        var expected = JsonNode.Parse("""
            {
                "id": "00000000-0000-0000-0000-000000000001",
                "name": "Father Pio statue",
                "description": "A very inspiring and relaxing spot. Very ideal for being alive.",
                "latitude": 12.861341,
                "longitude": 48.067690,
                "isFixed": true,
                "isFree": false,
                "status": "Accepted",
                "cap": "00144",
                "price": 99.99,
                "weekSchedule": {
                    "Sunday": {"open":"00:00:00","close":"23:59:00"},
                    "Monday": {"open":"00:00:00","close":"23:59:00"},
                    "Tuesday": {"open":"00:00:00","close":"23:59:00"},
                    "Wednesday": {"open":"00:00:00","close":"23:59:00"},
                    "Thursday": {"open":"00:00:00","close":"23:59:00"},
                    "Friday": {"open":"00:00:00","close":"23:59:00"},
                    "Saturday": {"open":"00:00:00","close":"23:59:00"}
                },
                "municipality": "Lignano",
                "province": "Udine",
                "sourceUrl": "https://example.com/father-pio-statue",
                "coverImageUrl": null,
                "proposedBy": "17287e3c-4f5b-4a1d-9c2e-8f6b7e8c9d1a",
                "createdAt": "2024-01-01T12:00:00",
                "updatedAt": "2024-01-02T12:00:00",
                "approvedBy": "3f2e1d4c-5b6a-4e7f-8c9d-0a1b2c3d4e5f",
                "approvedAt": "2024-01-03T12:00:00",
                "canAddToItinerary": true
            }
            """);

        // String expectedString = expected.ToJsonString();
        // String actualString = stop.GetJSONData().ToJsonString();
        Assert.IsTrue(JsonNode.DeepEquals(expected, stop.GetJSONData()));
        Assert.IsTrue(JsonNode.DeepEquals(expected, JsonNode.Parse(((IDataModel)stop).GetJSONDataString())));
    }

    /// <summary>
    /// Checks that valid numeric CAPs are zero-padded and that invalid legacy values yield a null CAP.
    /// </summary>
    [TestMethod]
    [DataRow("144", "00144")]
    [DataRow("00144", "00144")]
    [DataRow("00000", null)]
    [DataRow("12.34", null)]
    [DataRow("100000", null)]
    public void NormalizesThePostalCode(string input, string? expected)
    {
        var stop = TestSampleFactory.CreateSampleStop();
        stop.Cap = input;

        Assert.AreEqual(expected, stop.Cap);
    }
}
