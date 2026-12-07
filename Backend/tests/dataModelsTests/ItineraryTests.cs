using GYI.src.dataModels;
using GYI.src.enumerations;

namespace tests.dataModelsTests;

[TestClass]
public sealed class ItineraryTests
{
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

    [TestMethod]
    public void SerializesItineraryMetadataWithoutTheStoredCustomizationFlag()
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        var json = itinerary.GetJSONData();

        Assert.IsTrue(itinerary.IsCustomizable);
        Assert.IsFalse(json.ContainsKey("isCustomizable"));
        Assert.AreEqual("Lignano 'n' Pio", json["title"]?.GetValue<string>());
        Assert.AreEqual("Cultural", json["theme"]?.GetValue<string>());
        Assert.AreEqual("Liguria", json["geographicArea"]?.GetValue<string>());
        Assert.AreEqual("confirmed", json["status"]?.GetValue<string>());
    }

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
