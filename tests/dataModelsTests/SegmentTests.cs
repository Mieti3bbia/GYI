using GYI.src.dataModels;

namespace tests.dataModelsTests
{
    [TestClass]
    public sealed class SegmentTests
    {
        [TestMethod]
        public void TestSegmentCreation()
        {
            int itineraryId = 1; 
            Stop departureStop = TestSampleFactory.CreateSampleStop();
            Stop arrivalStop = TestSampleFactory.CreateSampleStop();
            short order = 1;

            Segment testedSegment = new(itineraryId, departureStop, arrivalStop, order);

            Assert.IsNotNull(testedSegment);
            Assert.AreEqual(itineraryId, testedSegment.ItineraryId);
            Assert.AreEqual(departureStop, testedSegment.DepartureStop);
            Assert.AreEqual(arrivalStop, testedSegment.ArrivalStop);
            Assert.AreEqual(order, testedSegment.Order);

            // TODO: implement JSON generation tests

            // TODO: make this test work
            // Assert.IsNull(new Segment(-1, departureStop, departureStop, -1));
        }
    }
}