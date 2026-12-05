using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// An itinerary exposed to clients, including its stops in visit order.
/// </summary>
public class Itinerary : IDataModel
{
    public Itinerary(FYI.DataModels.Entities.Itinerary metadata, IEnumerable<Stop> stops)
    {
        Metadata = metadata;
        Stops = stops.ToList();
    }

    internal FYI.DataModels.Entities.Itinerary Metadata { get; }

    /// <summary>The itinerary's unique identifier.</summary>
    public Guid Id { get => Metadata.Id; set => Metadata.Id = value; }

    /// <summary>The itinerary's title.</summary>
    public string Title { get => Metadata.Title; set => Metadata.Title = value; }

    /// <summary>The itinerary's theme, or <see langword="null"/> when unset.</summary>
    public string? Theme { get => Metadata.Theme; set => Metadata.Theme = value; }

    /// <summary>The itinerary's description.</summary>
    public string Description { get => Metadata.Description; set => Metadata.Description = value; }

    /// <summary>The geographic area the itinerary covers, or <see langword="null"/> when unset.</summary>
    public string? GeographicArea { get => Metadata.GeographicArea; set => Metadata.GeographicArea = value; }

    /// <summary>The itinerary's publication status.</summary>
    public ItineraryStatus Status { get => Metadata.Status; set => Metadata.Status = value; }

    /// <summary>Whether the itinerary accepts stops that charge a fee.</summary>
    public bool AcceptsEconomicStops { get => Metadata.AcceptsEconomicStops; set => Metadata.AcceptsEconomicStops = value; }

    /// <summary>The average trip price in euro, or <see langword="null"/> when economic stops are not accepted.</summary>
    public decimal? AverageTripPrice { get => Metadata.AverageTripPrice; set => Metadata.AverageTripPrice = value; }

    /// <summary>The identifier of the user who created the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? CreatedBy { get => Metadata.CreatedBy; set => Metadata.CreatedBy = value; }

    /// <summary>The identifier of the user who last updated the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? UpdatedBy { get => Metadata.UpdatedBy; set => Metadata.UpdatedBy = value; }

    /// <summary>When the itinerary was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get => Metadata.CreatedAt; set => Metadata.CreatedAt = value; }

    /// <summary>When the itinerary was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get => Metadata.UpdatedAt; set => Metadata.UpdatedAt = value; }

    /// <summary>The itinerary's stops in visit order. Supposedly ordered by sequence of travel.</summary>
    public List<Stop> Stops { get; set; }

    /// <summary>
    /// Returns the consecutive segments between the itinerary's stops.
    /// </summary>
    /// <returns>One segment per adjacent pair of stops, ordered by visit order.</returns>
    public IReadOnlyList<Segment> GetSegments()
        {
            List<Stop> approvedOrderedStopsList = GetApprovedStops();

            if(approvedOrderedStopsList.Count < 2)
            {
                return [];
            }

            List<Segment> listOfSegmentsToReturn = [];
            for(short i = 0; i < approvedOrderedStopsList.Count - 1; i++)
            {
                Stop departureStop = approvedOrderedStopsList[i];
                Stop arrivalStop = approvedOrderedStopsList[i + 1];
                Segment segment = new(Id, departureStop.Id, arrivalStop.Id, i);

                listOfSegmentsToReturn.Add(segment);
            }

            return listOfSegmentsToReturn;
        }
    // public IReadOnlyList<Segment> GetSegments() =>
    //     Stops.Zip(Stops.Skip(1), (departure, arrival) => (departure, arrival))
    //          .Select((pair, index) => new Segment(Id, pair.departure.Id, pair.arrival.Id, index + 1))
    //          .ToArray();


    /// <summary>
    /// Adds a stop to the orderedStopsList of this itinerary at the specified index.
    ///     The index is 0-based, and if it is negative, the stop will be added at the end of the list.
    ///     When inserting a stop at a specific index, the item previously at that index will become the next item of the inserted stop, 
    ///         so to insert a stop as the last item, the index must exceed the last index of the list by one or be negative (or not provided).
    /// The method ensures that the same stop is not added in two consecutive positions, which would be an invalid itinerary.
    /// </summary>
    /// <returns>The operation outcome.</returns>
    public bool AddFacultativeStop(Stop stop, int index = -1)
    {
        if (!AcceptsEconomicStops || stop.IsFixed)
        {
            return false;
        }

        if(index < 0 || index > Stops.Count-1)
        {
            index = Stops.Count; // To insert item as last the index must exceed the last index
        }
        bool hasNext = index < Stops.Count - 1; // check to avoid out of bound exception

        // Ensuring to not have the same stop in two consecutive positions, which would be an invalid itinerary.
        if(Stops[index-1].Equals(stop) || // check the previous element
            hasNext && Stops[index].Equals(stop)) // check the next element (if there is one)
        {
            return false; // insertion refused
        }

        Stops.Insert(index, stop);
        return Stops[index].Equals(stop);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <returns></returns>
    public List<Stop> GetApprovedStops()
        {
            List<Stop> listToReturn = [];
            for (int i = 0; i < Stops.Count; i++)
            {
                Stop selectedStop = Stops[i];

                if (selectedStop.Status == PublicationStatusEnum.Accepted.ToString())
                {
                    listToReturn.Add(selectedStop);
                }
            }
            return listToReturn;
        }


    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);


    // override object.Equals
    public override bool Equals(object? obj)
    {
        //
        // See the full list of guidelines at
        //   http://go.microsoft.com/fwlink/?LinkID=85237
        // and also the guidance for operator== at
        //   http://go.microsoft.com/fwlink/?LinkId=85238
        //
        
        if (obj == null || GetType() != obj.GetType())
        {
            return false;
        }
        
        Itinerary other = (Itinerary)obj;
        List<Stop> otherStops = other.Stops;
        if(Stops.Count != otherStops.Count)
        {
            return false;
        }
        for(int i = 0; i < Stops.Count; i++)
        {
            if(!Stops[i].Equals(otherStops[i]))
            {
                return false;
            }
        }
        return true; // the two itineraries are equal if they have the same orderedStopsList
    }
    
    // override object.GetHashCode
    public override int GetHashCode()
    {
        int hash = 0; 
        for(int i = 0; i < Stops.Count; i++)
        {
            hash ^= Stops[i].GetHashCode();
        }
        return hash;
    }
}
