using System.Text.Json;
using System.Text.Json.Nodes;
using GYI.src.dataModels;
using GYI.src.dataModels.interfaces;

namespace tests.Models;

/// <summary>
/// Fixed-stop eligibility, postal code formatting, and serialization of catalog metadata.
/// </summary>
[TestClass]
public sealed class StopTests
{
    /// <summary>Fixed stops include the closing instant and discard seconds from supplied times.</summary>
    [TestMethod]
    public void ReversedHoursKeepMinutePrecisionAndInclusiveEndpoints()
    {
        var stop = TestSampleFactory.CreateSampleStop();
        var monday = new DateTime(2026, 12, 28);
        stop.WeekSchedule = new()
        {
            [DayOfWeek.Monday] = new(new TimeOnly(17, 30, 45), new TimeOnly(9, 15, 30))
        };

        Assert.IsFalse(stop.IsOpen(monday.AddHours(9).AddMinutes(14)));
        Assert.IsTrue(stop.IsOpen(monday.AddHours(9).AddMinutes(15)));
        Assert.IsTrue(stop.IsOpen(monday.AddHours(17).AddMinutes(30)));
        Assert.IsFalse(stop.IsOpen(monday.AddHours(17).AddMinutes(30).AddSeconds(1)));
        Assert.IsFalse(stop.IsOpen(monday.AddDays(1).AddHours(12)));
    }

    /// <summary>An empty schedule closes the entire week while a missing schedule uses independent defaults.</summary>
    [TestMethod]
    public void EmptyAndUnspecifiedSchedulesAreDistinct()
    {
        var stop = TestSampleFactory.CreateSampleStop();
        var noon = new DateTime(2026, 12, 28, 12, 0, 0);
        stop.WeekSchedule = [];
        Assert.IsFalse(stop.IsOpen(noon));
        stop.WeekSchedule = null;
        Assert.IsTrue(stop.IsOpen(noon));
        stop.WeekSchedule[noon.DayOfWeek].Close = new TimeOnly(10, 0);
        Assert.IsFalse(stop.IsOpen(noon));
        Assert.IsTrue(stop.IsOpen(noon.AddDays(1)));
    }

    [TestMethod]
    public void WeeklyScheduleCanBeDeserializedFromApiJson()
    {
        const string json = """{"Monday":{"open":"09:15:00","close":"17:30:00"}}""";
        var schedule = JsonSerializer.Deserialize<Dictionary<DayOfWeek, Stop.TimeLapse>>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.IsNotNull(schedule);
        Assert.HasCount(1, schedule);
        Assert.AreEqual(new TimeOnly(9, 15), schedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(17, 30), schedule[DayOfWeek.Monday].Close);
    }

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

    /// <summary>
    /// Verifies that the editable catalog fields accept and expose updated values.
    /// </summary>
    [TestMethod]
    public void StopSettersUpdateCatalogFields()
    {
        var stop = TestSampleFactory.CreateSampleStop();

        stop.Name = "Updated museum";
        stop.Description = "Updated description";
        stop.Latitude = 45;
        stop.Longitude = 12;
        stop.IsFixed = false;
        stop.Status = "Proposed";
        stop.Cap = "144";
        stop.Price = 42.50M;
        stop.Municipality = "Trieste";
        stop.Province = "TS";
        stop.SourceUrl = "https://example.com/updated";
        stop.CoverImageUrl = "https://example.com/cover.jpg";

        DateTime mondayAt1530 = new(2026, 12, 1, 15, 30, 0);

        Assert.AreEqual("Updated museum", stop.Name);
        Assert.AreEqual("Updated description", stop.Description);
        Assert.AreEqual(45, stop.Latitude);
        Assert.AreEqual(12, stop.Longitude);
        Assert.IsFalse(stop.IsFixed);
        Assert.IsFalse(stop.IsFree);
        Assert.IsTrue(stop.IsOpen(mondayAt1530));
        Assert.AreEqual("Proposed", stop.Status);
        Assert.AreEqual("00144", stop.Cap);
        Assert.AreEqual(42.50M, stop.Price);
        Assert.AreEqual("Trieste", stop.Municipality);
        Assert.AreEqual("TS", stop.Province);
        Assert.AreEqual("https://example.com/updated", stop.SourceUrl);
        Assert.AreEqual("https://example.com/cover.jpg", stop.CoverImageUrl);

        // Price values are rounded to two decimal places and cannot be negative.
        stop.Price = 42.506M;
        Assert.AreEqual(42.51M, stop.Price);

        stop.Price = -1M;
        Assert.AreEqual(0M, stop.Price);


        Dictionary<DayOfWeek, GYI.src.dataModels.Stop.TimeLapse>? newSchedule = null;

        // A missing schedule is normalized to a usable, non-null schedule.
        stop.WeekSchedule = newSchedule;
        Assert.IsNotNull(stop.WeekSchedule);
        Assert.IsTrue(stop.WeekSchedule.TryGetValue(DayOfWeek.Sunday, out _));
        Assert.IsTrue(stop.WeekSchedule.TryGetValue(DayOfWeek.Friday, out _));

        // A single day schedule will create a dictionary with only that day and with the time truncated to the minutes
        newSchedule = new Dictionary<DayOfWeek, GYI.src.dataModels.Stop.TimeLapse>
        {
            [DayOfWeek.Monday] = new GYI.src.dataModels.Stop.TimeLapse(
                new TimeOnly(12, 10, 45), new TimeOnly(13, 15, 12))
        };
        stop.WeekSchedule = newSchedule;
        Assert.AreEqual(new TimeOnly(12, 10), stop.WeekSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(13, 15), stop.WeekSchedule[DayOfWeek.Monday].Close);
        Assert.IsTrue(stop.WeekSchedule.TryGetValue(DayOfWeek.Monday, out _));
        Assert.IsFalse(stop.WeekSchedule.TryGetValue(DayOfWeek.Friday, out _));

        // A scheduling with equal times will have the ending postponed by one hour
        newSchedule = new Dictionary<DayOfWeek, GYI.src.dataModels.Stop.TimeLapse>
        {
            [DayOfWeek.Monday] = new GYI.src.dataModels.Stop.TimeLapse(
                new TimeOnly(12, 10, 45), new TimeOnly(12, 10, 12))
        };
        stop.WeekSchedule = newSchedule;
        Assert.AreEqual(new TimeOnly(12, 10), stop.WeekSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(13, 10), stop.WeekSchedule[DayOfWeek.Monday].Close);

        // If the closing time is before the opening time, they are switched during assignment
        newSchedule = new Dictionary<DayOfWeek, GYI.src.dataModels.Stop.TimeLapse>
        {
            [DayOfWeek.Monday] = new GYI.src.dataModels.Stop.TimeLapse(
                new TimeOnly(13, 0), new TimeOnly(12, 0))
        };
        stop.WeekSchedule = newSchedule;
        Assert.AreEqual(new TimeOnly(12, 0), stop.WeekSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(13, 0), stop.WeekSchedule[DayOfWeek.Monday].Close);
    }
}
