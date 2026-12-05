using GYI.src.dataModels;

namespace tests.dataModelsTests
{
    [TestClass]
    public sealed class SegmentTests
    {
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

            // TODO: make this test work
            // Assert.IsNull(new Segment(-1, departureStop, departureStop, -1));
        }

        [TestMethod]
        public void TestSegmentJSONGeneration()
        {
            //TODO: implement JSON generation tests
        }
    }
}