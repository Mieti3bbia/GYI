using GYI.src.dataModels;
using GYI.src.factories;
using GYI.src.enumerations;

namespace tests.dataModelsTests
{
    [TestClass]
    public sealed class ItineraryTests
    {
        [TestMethod]
        public void TestItineraryFactory()
        {
            Itinerary testedItinerary = ItineraryFactory.CreateItinerary(
                TestSampleFactory.sampleItineraryID, TestSampleFactory.sampleItineraryTitle, 
                TestSampleFactory.sampleItineraryDescription, TestSampleFactory.sampleItineraryStatus, 
                TestSampleFactory.sampleItineraryCreator, TestSampleFactory.sampleItineraryPublisher, 
                TestSampleFactory.sampleItineraryCreationDate, TestSampleFactory.sampleItineraryPublicationDate, 
                TestSampleFactory.sampleItineraryCustomizableFlag, TestSampleFactory.sampleItineraryOrderedStopsList.ToList()
            );
            TestItineraryParameters(testedItinerary);
        }

        [TestMethod]
        public void TestItineraryCreation()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            TestItineraryParameters(testedItinerary);

            //TODO: implement JSON generation tests
        }

        [TestMethod]
        public void TestItineraryStopLogic()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            Itinerary checkItinerary = TestSampleFactory.CreateSampleItinerary();
            checkItinerary.ID = 666;
            checkItinerary.Title = "Lignano 'n' Pio (edited)";
            Stop stop999 = TestSampleFactory.CreateSampleStop();
            stop999.ID = 999;
            stop999.Name = "stop_ID999";

            // check approved stops recognition
            Assert.HasCount(TestSampleFactory.sampleItineraryListApprovedCount, testedItinerary.GetApprovedStops());

            // check itineraries equalities, stop insertion and getter
            Assert.AreEqual(checkItinerary, testedItinerary); // only the orderedStopsList establishes equality.
            Assert.IsFalse(testedItinerary.AddFacultativeStop(stop999)); // false with fixed stop
            Assert.AreEqual(checkItinerary, testedItinerary);

            stop999.Type = StopTypeEnum.Facultative;
            Stop sampleStop = TestSampleFactory.CreateSampleStop();
            sampleStop.Type = StopTypeEnum.Facultative;
            sampleStop.ID = 1234;
            Assert.IsTrue(testedItinerary.AddFacultativeStop(stop999)); // true with facultative stop
            Assert.IsTrue(testedItinerary.AddFacultativeStop(sampleStop, 1));
            Assert.IsTrue(testedItinerary.AddFacultativeStop(stop999, 1));
            Assert.AreEqual(stop999, testedItinerary.GetAllStops()[1]);
            Assert.AreEqual(sampleStop, testedItinerary.GetAllStops()[2]);
            Assert.AreEqual(stop999, testedItinerary.GetAllStops().Last());
            Assert.AreNotEqual(checkItinerary, testedItinerary); // added new stops, so the itineraries are no longer equal
        }

        [TestMethod]
        public void TestSegmentsGeneration()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            List<Segment> testedSegmentList = testedItinerary.GetSegments();
            List<Segment> sampleSegmentList = TestSampleFactory.sampleSegmentList;

            Assert.HasCount(sampleSegmentList.Count, testedSegmentList);
            for (int i = 0; i < testedSegmentList.Count; i++)
            {
                Assert.AreEqual(sampleSegmentList[i], testedSegmentList[i]);
            }
        }


        private static void TestItineraryParameters(Itinerary testedItinerary)
        {
            Assert.IsNotNull(testedItinerary);
            Assert.AreEqual(TestSampleFactory.sampleItineraryID, testedItinerary.ID);
            Assert.AreEqual(TestSampleFactory.sampleItineraryTitle, testedItinerary.Title);
            Assert.AreEqual(TestSampleFactory.sampleItineraryDescription, testedItinerary.Description);
            Assert.AreEqual(TestSampleFactory.sampleItineraryStatus, testedItinerary.Status);
            Assert.AreEqual(TestSampleFactory.sampleItineraryCreator, testedItinerary.Created_by);
            Assert.AreEqual(TestSampleFactory.sampleItineraryPublisher, testedItinerary.Updated_by);
            Assert.AreEqual(TestSampleFactory.sampleItineraryCreationDate, testedItinerary.Created_at);
            Assert.AreEqual(TestSampleFactory.sampleItineraryPublicationDate, testedItinerary.Updated_at);
            Assert.AreEqual(TestSampleFactory.sampleItineraryCustomizableFlag, testedItinerary.Is_customizable);

            List<Stop> testedStopsList = testedItinerary.GetAllStops();
            for(int i = 0; i < TestSampleFactory.sampleItineraryOrderedStopsList.Count; i++)
            {
                Assert.AreEqual(TestSampleFactory.sampleItineraryOrderedStopsList[i], testedStopsList[i]);
            }
        }
    }
}