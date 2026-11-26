using GYI.src.dataModels;
using GYI.src.enumerations;

namespace tests
{
    public static class TestSampleFactory
    {
        public static readonly int sampleStopID = 1;
        public static readonly StopTypeEnum sampleStopType = StopTypeEnum.Fixed;
        public static readonly PublicationStatusEnum sampleStopStatus = PublicationStatusEnum.Accepted;
        public static readonly int sampleStopCAP = 66666;
        public static readonly string sampleStopName = "Father Pio statue";
        public static readonly string sampleStopDescription = "A very inspiring and relaxing spot. Very ideal for being alive.";
        public static readonly float sampleStopPrice = 99.99f;
        public static readonly double[] sampleStopCoordinates = [48.067690, 12.861341];
        public static readonly string sampleStopCreator = "The Church";
        public static readonly DateTime sampleStopCreationDate = new(1);
        public static readonly DateTime sampleStopAcceptationDate = new(2);
        public static Stop CreateSampleStop()
        {
            return new(sampleStopID, sampleStopType, sampleStopStatus, sampleStopCAP, sampleStopName, sampleStopDescription, 
                        sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], 
                        sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate);
        }


        public static readonly int sampleItineraryID = 1;
        public static readonly string sampleItineraryTitle = "Lignano 'n' Pio";
        public static readonly string sampleItineraryDescription = "A wholesome trip through one of most beautiful villages in Italy! The famous Lignano; next to Paris.";
        public static readonly PublicationStatusEnum sampleItineraryStatus = PublicationStatusEnum.Accepted;
        public static readonly string sampleItineraryCreator = "The Honorable Lignano Mayor";
        public static readonly string sampleItineraryPublisher = "Self-published";
        public static readonly DateTime sampleItineraryCreationDate = new(1);
        public static readonly DateTime sampleItineraryPublicationDate = new(2);
        public static readonly bool sampleItineraryCustomizableFlag = true;
        public static readonly List<Stop> sampleItineraryOrderedStopsList = [
            // the 'getAcceptedStops()' method should return 3 elements, which means 2 segments (0->3->4).
            // those stops differ for ID, name, type and status (not all combinations but still covering all cases)
            new Stop(0, StopTypeEnum.Fixed,         PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID0", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
            new Stop(1, StopTypeEnum.Fixed,         PublicationStatusEnum.Proposed, sampleStopCAP,  "stop_ID1", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
            new Stop(2, StopTypeEnum.Fixed,         PublicationStatusEnum.Unknown, sampleStopCAP,   "stop_ID2", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
            new Stop(3, StopTypeEnum.Facultative,   PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID3", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
            new Stop(4, StopTypeEnum.Facultative,   PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID4", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate)
        ];
        public static readonly List<Segment> sampleSegmentList = [
            new Segment(1, 
                        new Stop(0, StopTypeEnum.Fixed,         PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID0", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
                        new Stop(3, StopTypeEnum.Facultative,   PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID3", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
                        0), 
            new Segment(1,
                        new Stop(3, StopTypeEnum.Facultative,   PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID3", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
                        new Stop(4, StopTypeEnum.Facultative,   PublicationStatusEnum.Accepted, sampleStopCAP,  "stop_ID4", sampleStopDescription, sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], sampleStopCreator, sampleStopCreationDate, sampleStopAcceptationDate), 
                        0)
        ];
        public static readonly int sampleItineraryListApprovedCount = 3;
        public static Itinerary CreateSampleItinerary()
        {
            return new(sampleItineraryID, sampleItineraryTitle, sampleItineraryDescription, sampleItineraryStatus, 
                        sampleItineraryCreator, sampleItineraryPublisher, sampleItineraryCreationDate, 
                        sampleItineraryPublicationDate, sampleItineraryCustomizableFlag, 
                        sampleItineraryOrderedStopsList.ToList());
        }
    }
}