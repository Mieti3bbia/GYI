using GYI.src.dataModels;

namespace tests.Models
{
    /// <summary>
    /// The identity, endpoints, and order carried by the segment value object.
    /// </summary>
    [TestClass]
    public sealed class SegmentTests
    {
        /// <summary>
        /// Checks that the constructor copies the itinerary ID, both endpoint IDs, and the supplied position.
        /// </summary>
        [TestMethod]
        public void TestSegmentCreation()
        {
            Guid itineraryId = Guid.Parse("00000000-0000-0000-0000-000000000001");
            Stop departureStop = TestSampleFactory.CreateSampleStop();
            Stop arrivalStop = TestSampleFactory.CreateSampleStop();
            short order = 1;

            Segment testedSegment = new(itineraryId, departureStop.Id, arrivalStop.Id, order);

            Assert.IsNotNull(testedSegment);
            Assert.AreEqual(itineraryId, testedSegment.ItineraryId);
            Assert.AreEqual(departureStop.Id, testedSegment.DepartureStopId);
            Assert.AreEqual(arrivalStop.Id, testedSegment.ArrivalStopId);
            Assert.AreEqual(order, testedSegment.Order);
        }
    }
}
