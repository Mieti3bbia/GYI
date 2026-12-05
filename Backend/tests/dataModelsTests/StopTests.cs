using System.Text.Json.Nodes;

using GYI.src.dataModels;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;


namespace tests.dataModelsTests
{
    [TestClass]
    public sealed class StopTest
    {

        JsonObject expectedJSON = TestSampleFactory.sampleStopJSON;


        [TestMethod]
        public void TestStopCreation()
        {
            Stop testedStop = TestSampleFactory.CreateSampleStop();
            Assert.IsNotNull(testedStop);
            Assert.AreEqual(TestSampleFactory.sampleStopID, testedStop.Id);
            Assert.AreEqual(TestSampleFactory.sampleStopIsFixed, testedStop.IsFixed);
            Assert.AreEqual(TestSampleFactory.sampleStopStatus.ToString(), testedStop.Status);
            Assert.AreEqual(TestSampleFactory.sampleStopCAP.ToString(), testedStop.Cap);
            Assert.AreEqual(TestSampleFactory.sampleStopName, testedStop.Name);
            Assert.AreEqual(TestSampleFactory.sampleStopDescription, testedStop.Description);
            Assert.AreEqual(TestSampleFactory.sampleStopPrice, testedStop.Price);
            Assert.AreEqual(TestSampleFactory.sampleStopCoordinates[0], testedStop.Longitude);
            Assert.AreEqual(TestSampleFactory.sampleStopCoordinates[1], testedStop.Latitude);
            Assert.AreEqual(TestSampleFactory.sampleStopProposedBy, testedStop.ProposedBy);
            Assert.AreEqual(TestSampleFactory.sampleStopCreatedAt, testedStop.CreatedAt);
            Assert.AreEqual(TestSampleFactory.sampleStopApprovedAt, testedStop.ApprovedAt);

            // TODO: Consider implementing those tests about creation failures
            // // Accept: null acceptation date with 'proposed' status
            // Assert.IsNotNull(new Stop(TestSampleFactory.sampleStopID, TestSampleFactory.sampleStopType, 
            //                             PublicationStatusEnum.Proposed, TestSampleFactory.sampleStopCAP, TestSampleFactory.sampleStopName, TestSampleFactory.sampleStopDescription, TestSampleFactory.sampleStopPrice, TestSampleFactory.sampleStopCoordinates[0], TestSampleFactory.sampleStopCoordinates[1], TestSampleFactory.sampleStopCreator, TestSampleFactory.sampleStopCreationDate, 
            //                             null)
            //                 );
            // // Refuse: null acceptation date with 'accepted' status
            // Assert.IsNotNull(new Stop(TestSampleFactory.sampleStopID, TestSampleFactory.sampleStopType, 
            //                             PublicationStatusEnum.Accepted, TestSampleFactory.sampleStopCAP, TestSampleFactory.sampleStopName, TestSampleFactory.sampleStopDescription, TestSampleFactory.sampleStopPrice, TestSampleFactory.sampleStopCoordinates[0], TestSampleFactory.sampleStopCoordinates[1], TestSampleFactory.sampleStopCreator, TestSampleFactory.sampleStopCreationDate, 
            //                             null)
            //                 );
            // // Refuse: too low cap, negative price, negative coordinates
            // Assert.IsNull(new Stop(-1, TestSampleFactory.sampleStopType, TestSampleFactory.sampleStopStatus, 0, TestSampleFactory.sampleStopName, 
            //                          TestSampleFactory.sampleStopDescription, -1.0f, -200, -200, TestSampleFactory.sampleStopCreator, TestSampleFactory.sampleStopCreationDate, TestSampleFactory.sampleStopAcceptationDate)
            //             );
            // // Refuse: too high cap, too high coordinates, acceptation date lower or equal creation date
            // Assert.IsNull(new Stop(TestSampleFactory.sampleStopID, TestSampleFactory.sampleStopType, TestSampleFactory.sampleStopStatus, 100000, 
            //                          TestSampleFactory.sampleStopName, TestSampleFactory.sampleStopDescription, TestSampleFactory.sampleStopPrice, 
            //                         200, 200, TestSampleFactory.sampleStopCreator, new DateTime(1), new DateTime(1))
            //             );

            
            // testedStop = new Stop(TestSampleFactory.sampleStopID, TestSampleFactory.sampleStopType, TestSampleFactory.sampleStopStatus, 
            //                          TestSampleFactory.sampleStopCAP, "", "", TestSampleFactory.sampleStopPrice, 
            //                          TestSampleFactory.sampleStopCoordinates[0], TestSampleFactory.sampleStopCoordinates[1], "", 
            //                          TestSampleFactory.sampleStopCreationDate, TestSampleFactory.sampleStopAcceptationDate);
            // Assert.IsNotEmpty(testedStop.Name);
            // Assert.IsNotEmpty(testedStop.Description);
            // Assert.IsNotEmpty(testedStop.Proposed_by);

            // shares only the same ID and Name of 'testedStop'
            Stop checkStop = new(new FYI.DataModels.Entities.Stop
                {
                    Id = TestSampleFactory.sampleStopID, IsFixed = false, Status = PublicationStatusEnum.Unknown.ToString(), Cap = 99999, 
                    Name = TestSampleFactory.sampleStopName, Description = "So many 9s", Price = 9999.0m, 
                    CoordinateX = 9.0m, CoordinateY = 9.0m, Municipality = "9 municipality", Province = "9 province", 
                    SourceUrl = "https://example.com/99-master", ProposedBy = Guid.Parse("00000000-0000-0000-0000-000000000099"), ApprovedBy = null, 
                    CreatedAt = new DateTime(99), UpdatedAt = new DateTime(999), ApprovedAt = null
                });
            Assert.AreEqual(checkStop, testedStop); // equal because same ID and name
        
            checkStop.Id = Guid.Parse("00000000-0000-0000-0000-000000000999");
            Assert.AreEqual(checkStop, testedStop); // equal because same name
            checkStop.Id = testedStop.Id;

            checkStop.Name = "The 999";
            Assert.AreEqual(checkStop, testedStop); //  equal because same ID

            checkStop.Id = Guid.Parse("00000000-0000-0000-0000-000000009999");
            Assert.AreNotEqual(checkStop, testedStop); // not  equal because same different ID and name
        }

        [TestMethod]
        public void TestStopJSONGeneration()
        {
            //TODO: implement JSON generation tests
            // Assert.AreEqual(expectedJSON.ToJsonString(), testedStop.GetJSONData().ToJsonString());
            // Assert.AreEqual(expectedJSON.ToJsonString(), ((IDataModel)testedStop).GetJSONDataString());
        }
    }
}