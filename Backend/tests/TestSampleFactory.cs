using System.Text.Json.Nodes;
using GYI.src.dataModels;
using GYI.src.enumerations;
using FYI.DataModels.Entities;

// aliases for models
using StopModel = GYI.src.dataModels.Stop;
using StopEntity = FYI.DataModels.Entities.Stop;
using ItineraryModel = GYI.src.dataModels.Itinerary;
using ItineraryEntity = FYI.DataModels.Entities.Itinerary;

namespace tests
{
    public static class TestSampleFactory
    {
        //Guid stopID, bool isFixed, PublicationStatusEnum status, int cap, string name, string description, decimal price, decimal coordinateX, decimal coordinateY, string municipality, string province, string sourceUrl, Guid? proposedBy, Guid? approvedBy, DateTime? createdAt, DateTime? updatedAt, DateTime? approvedAt
        public static readonly Guid sampleStopID = Guid.Parse("00000000-0000-0000-0000-000000000001");
        public static readonly bool sampleStopIsFixed = true;
        public static readonly PublicationStatusEnum sampleStopStatus = PublicationStatusEnum.Accepted;
        public static readonly int sampleStopCAP = 66666;
        public static readonly string sampleStopName = "Father Pio statue";
        public static readonly string sampleStopDescription = "A very inspiring and relaxing spot. Very ideal for being alive.";
        public static readonly decimal sampleStopPrice = 99.99m;
        public static readonly decimal[] sampleStopCoordinates = [48.067690m, 12.861341m];
        public static readonly string sampleStopMunicipality = "Lignano";
        public static readonly string sampleStopProvince = "Udine";
        public static readonly string sampleStopSourceUrl = "https://example.com/father-pio-statue";
        public static readonly Guid? sampleStopProposedBy = Guid.Parse("17287e3c-4f5b-4a1d-9c2e-8f6b7e8c9d1a");
        public static readonly Guid? sampleStopApprovedBy = Guid.Parse("3f2e1d4c-5b6a-4e7f-8c9d-0a1b2c3d4e5f");
        public static readonly DateTime? sampleStopCreatedAt = new DateTime(2024, 1, 1, 12, 0, 0);
        public static readonly DateTime? sampleStopUpdatedAt = new DateTime(2024, 1, 2, 12, 0, 0);
        public static readonly DateTime? sampleStopApprovedAt = new DateTime(2024, 1, 3, 12, 0, 0);
        public static GYI.src.dataModels.Stop CreateSampleStop()
        {
            // return new GYI.src.dataModels.Stop(sampleStopID, sampleStopIsFixed, sampleStopStatus, sampleStopCAP, sampleStopName, sampleStopDescription, 
            //             sampleStopPrice, sampleStopCoordinates[0], sampleStopCoordinates[1], 
            //             sampleStopMunicipality, sampleStopProvince, sampleStopSourceUrl, sampleStopProposedBy, sampleStopApprovedBy,
            //             sampleStopCreatedAt, sampleStopUpdatedAt, sampleStopApprovedAt);
            return new StopModel(new StopEntity
                {
                    Id = sampleStopID, IsFixed = sampleStopIsFixed, Status = sampleStopStatus.ToString(), Cap = sampleStopCAP, Name = sampleStopName, 
                    Description = sampleStopDescription, Price = sampleStopPrice, 
                    CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], 
                    Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, 
                    ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, 
                    CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt
                });
        }

        public static readonly JsonObject sampleStopJSON = new()
        {
            ["id"] = sampleStopID,
            ["is_fixed"] = sampleStopIsFixed,
            ["status"] = sampleStopStatus.ToString(),
            ["cap"] = sampleStopCAP,
            ["name"] = sampleStopName,
            ["description"] = sampleStopDescription,
            ["price"] = sampleStopPrice,
            ["coordinate_x"] = sampleStopCoordinates[0],
            ["coordinate_y"] = sampleStopCoordinates[1],
            ["municipality"] = sampleStopMunicipality,
            ["province"] = sampleStopProvince,
            ["source_url"] = sampleStopSourceUrl,
            ["proposed_by"] = sampleStopProposedBy,
            ["approved_by"] = sampleStopApprovedBy,
            ["creation_date"] = sampleStopCreatedAt?.ToString("o") ?? string.Empty,  // ISO 8601 format
            ["updated_date"] = sampleStopUpdatedAt?.ToString("o") ?? string.Empty,
            ["approval_date"] = sampleStopApprovedAt?.ToString("o") ?? string.Empty   // ISO 8601 format
        };



        // Guid itineraryID, string title, string description, string theme, string geographicArea, ItineraryStatus status, Guid? createdBY, Guid? updatedBy, DateTime? createdAt, DateTime? updatedAt, bool acceptsEconomicStops, decimal? averageTripPrice, List<Stop>? orderedStopsList
        public static readonly Guid sampleItineraryID = Guid.Parse("00000000-0000-0000-0000-000000000001");
        public static readonly string sampleItineraryTitle = "Lignano 'n' Pio";
        public static readonly string sampleItineraryTheme = "Cultural";
        public static readonly string sampleItineraryDescription = "A wholesome trip through one of most beautiful villages in Italy! The famous Lignano; next to Paris.";
        public static readonly string sampleItineraryGeographicArea = "Liguria";
        public static readonly ItineraryStatus sampleItineraryStatus = ItineraryStatus.Confirmed;
        public static readonly Guid? sampleItineraryCreatedBy = Guid.Parse("17287e3c-4f5b-4a1d-9c2e-8f6b7e8c9d1a");
        public static readonly Guid? sampleItineraryUpdatedBy = Guid.Parse("3f2e1d4c-5b6a-4e7f-8c9d-0a1b2c3d4e5f");
        public static readonly DateTime? sampleItineraryCreatedAt = new(1);
        public static readonly DateTime? sampleItineraryUpdatedAt = new(2);
        public static readonly bool sampleItineraryAcceptsEconomicStops = true;
        public static readonly bool sampleItineraryIsCustomizable = true;
        public static readonly decimal? sampleItineraryAverageTripPrice = 99.99m;

        // those stops differ for ID, name, fixed flag and status (not all combinations but still covering all cases)
        private static StopModel stop0 = new StopModel(new StopEntity
            {Id = Guid.Parse("00000000-0000-0000-0000-000000000000"), Name ="stop_ID0", IsFixed = true, Status = PublicationStatusEnum.Accepted.ToString(), Cap = sampleStopCAP, Description = sampleStopDescription, Price = sampleStopPrice, CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt});
        private static StopModel stop1 = new StopModel(new StopEntity
            {Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), Name = "stop_ID1", IsFixed = true, Status = PublicationStatusEnum.Proposed.ToString(), Cap = sampleStopCAP, Description = sampleStopDescription, Price = sampleStopPrice, CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt});
        private static StopModel stop2 = new StopModel(new StopEntity
            {Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), Name = "stop_ID2", IsFixed = true, Status = PublicationStatusEnum.Unknown.ToString(), Cap = sampleStopCAP, Description = sampleStopDescription, Price = sampleStopPrice, CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt});
        private static StopModel stop3 = new StopModel(new StopEntity
            {Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), Name = "stop_ID3", IsFixed = false, Status = PublicationStatusEnum.Accepted.ToString(), Cap = sampleStopCAP, Description = sampleStopDescription, Price = sampleStopPrice, CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt});
        private static StopModel stop4 = new StopModel(new StopEntity
            {Id = Guid.Parse("00000000-0000-0000-0000-000000000004"), Name = "stop_ID4", IsFixed = false, Status = PublicationStatusEnum.Accepted.ToString(), Cap = sampleStopCAP, Description = sampleStopDescription, Price = sampleStopPrice, CoordinateX = sampleStopCoordinates[0], CoordinateY = sampleStopCoordinates[1], Municipality = sampleStopMunicipality, Province = sampleStopProvince, SourceUrl = sampleStopSourceUrl, ProposedBy = sampleStopProposedBy, ApprovedBy = sampleStopApprovedBy, CreatedAt = sampleStopCreatedAt, UpdatedAt = sampleStopUpdatedAt, ApprovedAt = sampleStopApprovedAt});

        public static readonly List<StopModel> sampleItineraryOrderedStopsList = [
            // the 'getAcceptedStops()' method should return 3 elements, which means 2 segments (0->3->4).
            stop0, stop1, stop2, stop3, stop4
        ];
        public static readonly IReadOnlyList<Segment> sampleSegmentList = [
            new Segment(sampleItineraryID, stop0.Id, stop3.Id, 0),
            new Segment(sampleItineraryID, stop3.Id, stop4.Id, 1)
        ];
        public static readonly int sampleItineraryListApprovedCount = 3;


        public static ItineraryModel CreateSampleItinerary()
        {
            // Guid itineraryID, string title, string description, string theme, string geographicArea, ItineraryStatus status, Guid? createdBY, Guid? updatedBy, DateTime? createdAt, DateTime? updatedAt, bool acceptsEconomicStops, decimal? averageTripPrice, List<Stop>? orderedStopsList
            // return new(sampleItineraryID, sampleItineraryTitle, sampleItineraryDescription, sampleItineraryStatus, 
            //             sampleItineraryCreator, sampleItineraryPublisher, sampleItineraryCreationDate, 
            //             sampleItineraryPublicationDate, sampleItineraryCustomizableFlag, 
            //             sampleItineraryOrderedStopsList.ToList());
            return new ItineraryModel(new ItineraryEntity
                {Id = sampleItineraryID, Title = sampleItineraryTitle, Description = sampleItineraryDescription, Theme = sampleItineraryTheme, 
                GeographicArea = sampleItineraryGeographicArea, Status = sampleItineraryStatus, CreatedBy = sampleItineraryCreatedBy, 
                UpdatedBy = sampleItineraryUpdatedBy, CreatedAt = sampleItineraryCreatedAt, UpdatedAt = sampleItineraryUpdatedAt, 
                AcceptsEconomicStops = sampleItineraryAcceptsEconomicStops, AverageTripPrice = sampleItineraryAverageTripPrice, 
                IsCustomizable = sampleItineraryIsCustomizable}, sampleItineraryOrderedStopsList);
        }
    }
}