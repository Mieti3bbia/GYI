using System.Text.Json.Nodes;

using GYI.src.dataModels;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;


namespace tests.dataModelsTests
{
    [TestClass]
    public sealed class StopTest
    {

        JsonObject expectedJSON = new()
        {
            ["id"] = TestSampleFactory.sampleStopID,
            ["type"] = TestSampleFactory.sampleStopType.ToString(),
            ["status"] = TestSampleFactory.sampleStopStatus.ToString(),
            ["cap"] = TestSampleFactory.sampleStopCAP,
            ["name"] = TestSampleFactory.sampleStopName,
            ["description"] = TestSampleFactory.sampleStopDescription,
            ["price"] = TestSampleFactory.sampleStopPrice,
            ["coordinate_x"] = TestSampleFactory.sampleStopCoordinates[0],
            ["coordinate_y"] = TestSampleFactory.sampleStopCoordinates[1],
            ["proposed_by"] = TestSampleFactory.sampleStopCreator,
            ["creation_date"] = TestSampleFactory.sampleStopCreationDate,
            ["approval_date"] = TestSampleFactory.sampleStopAcceptationDate
        };


        [TestMethod]
        public void TestStopCreation()
        {
            Stop testedStop = TestSampleFactory.CreateSampleStop();
            Assert.IsNotNull(testedStop);
            Assert.AreEqual(TestSampleFactory.sampleStopID, testedStop.ID);
            Assert.AreEqual(TestSampleFactory.sampleStopType, testedStop.Type);
            Assert.AreEqual(TestSampleFactory.sampleStopStatus, testedStop.Status);
            Assert.AreEqual(TestSampleFactory.sampleStopCAP, testedStop.CAP);
            Assert.AreEqual(TestSampleFactory.sampleStopName, testedStop.Name);
            Assert.AreEqual(TestSampleFactory.sampleStopDescription, testedStop.Description);
            Assert.AreEqual(TestSampleFactory.sampleStopPrice, testedStop.Price);
            Assert.AreEqual(TestSampleFactory.sampleStopCoordinates[0], testedStop.Coordinate_x);
            Assert.AreEqual(TestSampleFactory.sampleStopCoordinates[1], testedStop.Coordinate_y);
            Assert.AreEqual(TestSampleFactory.sampleStopCreator, testedStop.Proposed_by);
            Assert.AreEqual(TestSampleFactory.sampleStopCreationDate, testedStop.Creation_date);
            Assert.AreEqual(TestSampleFactory.sampleStopAcceptationDate, testedStop.Approval_date);
            Assert.AreEqual(expectedJSON.ToJsonString(), testedStop.GetJSONData().ToJsonString());
            Assert.AreEqual(expectedJSON.ToJsonString(), ((IDataModel)testedStop).GetJSONDataString());

            // TODO: Make those tests work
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
            Stop checkStop = new(TestSampleFactory.sampleStopID, StopTypeEnum.Facultative, PublicationStatusEnum.Unknown, 999, 
                                TestSampleFactory.sampleStopName, "many 9s", 9999.0f, 9.0, 9.0, "99 Master", new DateTime(99), null);
            Assert.AreEqual(checkStop, testedStop); // equal because same ID and name
        
            checkStop.ID = 999;
            Assert.AreEqual(checkStop, testedStop); // equal because same name
            checkStop.ID = testedStop.ID;

            checkStop.Name = "999";
            Assert.AreEqual(checkStop, testedStop); //  equal because same ID

            checkStop.ID = 999;
            Assert.AreNotEqual(checkStop, testedStop); // not  equal because same different ID and name

            // TODO: consider also using coordinates as a parameter for equivalence
        }
    }
}