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
            Itinerary testedItinerary = new(new FYI.DataModels.Entities.Itinerary
                {
                    Id = TestSampleFactory.sampleItineraryID,
                    Title = TestSampleFactory.sampleItineraryTitle,
                    Description = TestSampleFactory.sampleItineraryDescription,
                    Theme = TestSampleFactory.sampleItineraryTheme,
                    GeographicArea = TestSampleFactory.sampleItineraryGeographicArea,
                    Status = TestSampleFactory.sampleItineraryStatus,
                    CreatedBy = TestSampleFactory.sampleItineraryCreatedBy,
                    UpdatedBy = TestSampleFactory.sampleItineraryUpdatedBy,
                    CreatedAt = TestSampleFactory.sampleItineraryCreatedAt,
                    UpdatedAt = TestSampleFactory.sampleItineraryUpdatedAt,
                    AcceptsEconomicStops = TestSampleFactory.sampleItineraryAcceptsEconomicStops, 
                    AverageTripPrice = TestSampleFactory.sampleItineraryAverageTripPrice, 
                    IsCustomizable = TestSampleFactory.sampleItineraryIsCustomizable
                }, 
                TestSampleFactory.sampleItineraryOrderedStopsList
            );
            TestItineraryParameters(testedItinerary);
        }

        [TestMethod]
        public void TestItineraryCreation()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            TestItineraryParameters(testedItinerary);
        }

        [TestMethod]
        public void TestItineraryStopLogic()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            Itinerary checkItinerary = TestSampleFactory.CreateSampleItinerary();
            checkItinerary.Id = Guid.Parse("00000000-0000-0000-0000-000000000066");
            checkItinerary.Title = "Lignano 'n' Pio (edited)";
            Stop stop99 = TestSampleFactory.CreateSampleStop();
            stop99.Id = Guid.Parse("00000000-0000-0000-0000-000000000999");
            stop99.Name = "stop_ID999";

            // check approved stops recognition
            Assert.HasCount(TestSampleFactory.sampleItineraryListApprovedCount, testedItinerary.GetApprovedStops());

            // check itineraries equalities, stop insertion and getter
            Assert.AreEqual(checkItinerary, testedItinerary); // only the orderedStopsList establishes equality.
            Assert.IsFalse(testedItinerary.AddFacultativeStop(stop99)); // false with fixed stop
            Assert.AreEqual(checkItinerary, testedItinerary);

            stop99.IsFixed = false;
            Stop sampleStop = TestSampleFactory.CreateSampleStop();
            sampleStop.IsFixed = false;
            sampleStop.Id = Guid.Parse("00000000-0000-0000-0000-000000000012");
            Assert.IsTrue(testedItinerary.AddFacultativeStop(stop99)); // true with facultative stop
            Assert.IsTrue(testedItinerary.AddFacultativeStop(sampleStop, 1));
            Assert.IsTrue(testedItinerary.AddFacultativeStop(stop99, 1));
            Assert.AreEqual(stop99, testedItinerary.Stops[1]);
            Assert.AreEqual(sampleStop, testedItinerary.Stops[2]);
            Assert.AreEqual(stop99, testedItinerary.Stops.Last());
            Assert.AreNotEqual(checkItinerary, testedItinerary); // added new stops, so the itineraries are no longer equal

            // TODO: implement more tests for stop removal, reordering, and other itinerary logic
        }

        [TestMethod]
        public void TestSegmentsGeneration()
        {
            Itinerary testedItinerary = TestSampleFactory.CreateSampleItinerary();
            IReadOnlyList<Segment> testedSegmentList = testedItinerary.GetSegments();
            IReadOnlyList<Segment> sampleSegmentList = TestSampleFactory.sampleSegmentList;

            Assert.HasCount(sampleSegmentList.Count, testedSegmentList);
            for (int i = 0; i < testedSegmentList.Count; i++)
            {
                Assert.AreEqual(sampleSegmentList[i], testedSegmentList[i]);
            }
        }

        [TestMethod]
        public void TestItineraryJSONGeneration()
        {
            //TODO: implement JSON generation tests
        }


        private static void TestItineraryParameters(Itinerary testedItinerary)
        {
            Assert.IsNotNull(testedItinerary);
            if (testedItinerary is not null)
            {
                Assert.AreEqual(TestSampleFactory.sampleItineraryID, testedItinerary.Id);
                Assert.AreEqual(TestSampleFactory.sampleItineraryTitle, testedItinerary.Title);
                Assert.AreEqual(TestSampleFactory.sampleItineraryDescription, testedItinerary.Description);
                Assert.AreEqual(TestSampleFactory.sampleItineraryTheme, testedItinerary.Theme);
                Assert.AreEqual(TestSampleFactory.sampleItineraryGeographicArea, testedItinerary.GeographicArea);
                Assert.AreEqual(TestSampleFactory.sampleItineraryStatus, testedItinerary.Status);
                Assert.AreEqual(TestSampleFactory.sampleItineraryCreatedBy, testedItinerary.CreatedBy);
                Assert.AreEqual(TestSampleFactory.sampleItineraryUpdatedBy, testedItinerary.UpdatedBy);
                Assert.AreEqual(TestSampleFactory.sampleItineraryCreatedAt, testedItinerary.CreatedAt);
                Assert.AreEqual(TestSampleFactory.sampleItineraryUpdatedAt, testedItinerary.UpdatedAt);
                Assert.AreEqual(TestSampleFactory.sampleItineraryAcceptsEconomicStops, testedItinerary.AcceptsEconomicStops);
                Assert.AreEqual(TestSampleFactory.sampleItineraryAverageTripPrice, testedItinerary.AverageTripPrice);
                
                // Assert.AreEqual(TestSampleFactory.sampleItineraryOrderedStopsList, testedItinerary.Stops);
                Assert.HasCount(TestSampleFactory.sampleItineraryOrderedStopsList.Count, testedItinerary.Stops);
                foreach (Stop stopToVerify in TestSampleFactory.sampleItineraryOrderedStopsList)
                {
                    Assert.Contains(stopToVerify, testedItinerary.Stops);
                }
            }
        }
    }
}