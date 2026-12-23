using GYI.src.dataModels;
using GYI.src.enumerations;

namespace tests.Models;

/// <summary>
/// Itinerary model behavior for ordered stops, derived segments, and the JSON contract.
/// </summary>
[TestClass]
public sealed class ItineraryTests
{
    /// <summary>
    /// Covers historical models with too few stops to form any adjacent pair.
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void HistoricalRoutesWithLessThanTwoStopsHaveNoSegments(int count)
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        itinerary.Stops = itinerary.Stops.Take(count).ToList();
        Assert.HasCount(0, itinerary.GetSegments());
    }

    /// <summary>
    /// Reverses the selected endpoints and checks both segment direction and preservation of the original
    /// stop objects.
    /// </summary>
    [TestMethod]
    public void ReorderingFixedStopsPreservesEachStopAndRebuildsItsAdjacentSegments()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var departure = itinerary.Stops[^1];
        var arrival = itinerary.Stops[0];
        itinerary.Stops = [departure, arrival];
        CollectionAssert.AreEqual(new[] { new Segment(itinerary.Id, departure.Id, arrival.Id, 1) },
            itinerary.GetSegments().ToArray());
        Assert.AreSame(departure, itinerary.Stops[0]);
        Assert.AreSame(arrival, itinerary.Stops[1]);
    }

    /// <summary>
    /// Compares independently constructed routes to check the initial visit sequence and ownership of each
    /// mutable stop list.
    /// </summary>
    [TestMethod]
    public void CreatesAnItineraryWithIndependentStopOrder()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var another = TestSampleFactory.CreateSampleItinerary();
        string[] expectedStops = ["stop_ID0", "stop_ID1", "stop_ID2", "stop_ID3", "stop_ID4"];

        Assert.AreEqual(ItineraryStatus.Confirmed, itinerary.Status);
        Assert.IsTrue(itinerary.AcceptsEconomicStops);
        Assert.AreNotSame(itinerary.Stops, another.Stops);
        CollectionAssert.AreEqual(
            expectedStops,
            itinerary.Stops.Select(stop => stop.Name).ToArray());
    }

    /// <summary>
    /// Checks public editorial metadata and the string publication status while the legacy customization
    /// field stays internal.
    /// </summary>
    [TestMethod]
    public void SerializesItineraryMetadataWithoutTheStoredCustomizationFlag()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var json = itinerary.GetJSONData();

        Assert.IsTrue(itinerary.IsCustomizable);
        Assert.IsFalse(json.ContainsKey("isCustomizable"));
        Assert.AreEqual("Lignano 'n' Pio", json["title"]?.GetValue<string>());
        Assert.AreEqual("Artistico", json["theme"]?.GetValue<string>());
        Assert.AreEqual("Liguria", json["geographicArea"]?.GetValue<string>());
        Assert.AreEqual("confirmed", json["status"]?.GetValue<string>());
    }

    /// <summary>
    /// Exercises the model's rules for appending or inserting optional stops at explicit positions.
    /// </summary>
    [TestMethod]
    public void InsertsAnOptionalStopInVisitOrder()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var optional = TestSampleFactory.CreateSampleStop();
        var originalStops = itinerary.Stops.ToArray();

        Assert.HasCount(3, itinerary.GetApprovedStops());
        Assert.IsFalse(itinerary.AddFacultativeStop(optional));
        CollectionAssert.AreEqual(originalStops, itinerary.Stops);

        optional.IsFixed = false;
        Assert.IsTrue(itinerary.AddFacultativeStop(optional));
        Assert.IsFalse(itinerary.AddFacultativeStop(optional));

        var another = TestSampleFactory.CreateSampleStop();
        another.IsFixed = false;
        Assert.IsTrue(itinerary.AddFacultativeStop(another, 1));
        Assert.IsTrue(itinerary.AddFacultativeStop(optional, 1));
        Assert.AreSame(optional, itinerary.Stops[1]);
        Assert.AreSame(another, itinerary.Stops[2]);
        Assert.AreSame(optional, itinerary.Stops[^1]);
    }

    /// <summary>At either end of the list an insertion has at most one neighbour to check.</summary>
    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(0, 3)]
    [DataRow(-1, 0)]
    [DataRow(10, 3)]
    public void OptionalStopsCanBeInsertedAtTheBoundaries(int index, int count)
    {
        var route = TestSampleFactory.CreateSampleItinerary();
        route.Stops = route.Stops.Take(count).ToList();
        var stop = TestSampleFactory.CreateSampleStop();
        stop.IsFixed = false;

        Assert.IsTrue(route.AddFacultativeStop(stop, index));
        Assert.HasCount(count + 1, route.Stops);
        Assert.AreSame(stop, route.Stops[index == 0 ? 0 : count]);
        Assert.HasCount(count, route.GetSegments());
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(1, 0)]
    [DataRow(4, 4)]
    [DataRow(5, 4)]
    public void AdjacentOptionalDuplicatesLeaveTheOrderUntouched(int insertAt, int existing)
    {
        var route = TestSampleFactory.CreateSampleItinerary();
        var stop = route.Stops[existing];
        stop.IsFixed = false;
        var initial = route.Stops.ToArray();

        Assert.IsFalse(route.AddFacultativeStop(stop, insertAt));
        CollectionAssert.AreEqual(initial, route.Stops);
    }

    [TestMethod]
    public void ClosedParticipationKeepsTheOriginalVisitOrder()
    {
        var route = TestSampleFactory.CreateSampleItinerary();
        route.AcceptsEconomicStops = false;
        var initial = route.Stops.ToArray();
        var optional = TestSampleFactory.CreateSampleStop();
        optional.IsFixed = false;

        Assert.IsFalse(route.AddFacultativeStop(optional, 2));
        CollectionAssert.AreEqual(initial, route.Stops);
    }

    /// <summary>
    /// Checks that segment order starts at one and each segment makes the next adjacent connection in the
    /// stored route.
    /// </summary>
    [TestMethod]
    public void BuildsOneBasedSegmentsForEveryAdjacentStop()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var stops = itinerary.Stops;
        Segment[] expected =
        [
            new(itinerary.Id, stops[0].Id, stops[1].Id, 1),
            new(itinerary.Id, stops[1].Id, stops[2].Id, 2),
            new(itinerary.Id, stops[2].Id, stops[3].Id, 3),
            new(itinerary.Id, stops[3].Id, stops[4].Id, 4)
        ];

        CollectionAssert.AreEqual(expected, itinerary.GetSegments().ToArray());
    }
}
