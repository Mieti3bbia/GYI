using GYI.src.enumerations;

using GYI.src.dataModels.interfaces;

using System.Text.Json.Nodes;


namespace GYI.src.dataModels
{
    /// <summary>
    /// Class representing an itinerary, which is a collection of stops and other metadata;
    /// supposed to be generated from the database table "itineraries" and the intermediate table "itinerary_stops".
    ///     The stops order is represented by the orderedStopsList field, which is an ordered list of Stop objects.
    /// </summary>
    public class Itinerary(int id, string title, string description, PublicationStatusEnum status,
                            string created_by, string updated_by, DateTime created_at, DateTime updated_at, 
                            bool is_customizable, List<Stop> orderedStopsList) : IDataModel
    {
        // fields belonging to the DB schema
        public int ID
        { get; set; } = id;
        public string Title
        { get; set; } = title;
        public string Description
        { get; set; } = description;
        public PublicationStatusEnum Status
        { get; set; } = status;
        public string Created_by  // fk to user
        { get; set; } = created_by;
        public string Updated_by  // fk to user
        { get; set; } = updated_by;
        public DateTime Created_at
        { get; set; } = created_at;
        public DateTime Updated_at
        { get; set; } = updated_at;
        public bool Is_customizable
        { get; set; } = is_customizable;

        // fields not belonging to the DB schema
        /// <summary>
        /// The stops in this list are supposed to be the same as the ones stored in the DB table "stops",
        ///     while their order is an information related to the intermediate table "itinerary_stops"
        ///     (which is not represented in the code as a class, but rather as an ordered list)
        /// </summary>
        private List<Stop> OrderedStopsList
        { get; set; } = orderedStopsList;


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
            if (!Is_customizable || stop.Type != StopTypeEnum.Facultative)
            {
                return false;
            }

            if(index < 0 || index > OrderedStopsList.Count-1)
            {
                index = OrderedStopsList.Count; // To insert item as last the index must exceed the last index
            }
            bool hasNext = index < OrderedStopsList.Count - 1; // check to avoid out of bound exception

            // Ensuring to not have the same stop in two consecutive positions, which would be an invalid itinerary.
            if(OrderedStopsList[index-1].Equals(stop) || // check the previous element
                hasNext && OrderedStopsList[index].Equals(stop)) // check the next element (if there is one)
            {
                // TODO: consider adding a log
                return false; // insertion refused
            }

            OrderedStopsList.Insert(index, stop);
            return OrderedStopsList[index].Equals(stop);
        }

        /// <summary>
        /// Removes a stop from the orderedStopsList of this itinerary.
        ///     The method ensures that fixed stops can't be removed, 
        ///     as they are set by the editor who has published the itinerary.
        /// </summary>
        public bool RemoveFacultativeStop(int index)
        {
            if (!Is_customizable)
            {
                return false;
            }
            
            if(index < 0 || index >= OrderedStopsList.Count)
            {
                return false; // invalid index
            }

            Stop stop = OrderedStopsList[index];
            if(stop.Type != StopTypeEnum.Facultative)
            {
                return false; // only facultative stops can be removed
            }

            OrderedStopsList.RemoveAt(index);
            return stop != OrderedStopsList[index]; // check if the stop was actually removed
        }

        public List<Stop> GetAllStops()
        {
            return OrderedStopsList;
        }

        public List<Stop> GetApprovedStops()
        {
            List<Stop> listToReturn = [];
            for (int i = 0; i < OrderedStopsList.Count; i++)
            {
                Stop selectedStop = OrderedStopsList[i];

                if (selectedStop.Status == PublicationStatusEnum.Accepted)
                {
                    listToReturn.Add(selectedStop);
                }
            }
            return listToReturn;
        }

        /// <summary>
        /// Returns a list of segments that connect the approved stops in the orderedStopsList of this itinerary.
        ///     Each segment connects two consecutive stops in the Stops list.
        /// The returned list contains on-demand generated Segment objects, which are not stored in the database,
        ///     however segments can provide the information related to the database table "itinerary_segments"
        ///     for eventual future implementations that may require it.
        /// </summary>
        /// <returns></returns>
        public List<Segment> GetSegments()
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
                Segment segment = new(ID, departureStop, arrivalStop, i);

                listOfSegmentsToReturn.Add(segment);
            }

            return listOfSegmentsToReturn;
        }

        
        // interface method
        public JsonObject GetJSONData()
        {
            return new JsonObject
            {
                ["id"] = ID,
                ["title"] = Title,
                ["description"] = Description,
                ["status"] = Status.ToString(),
                ["created_by"] = Created_by,
                ["updated_by"] = Updated_by,
                ["created_at"] = Created_at.ToString("o"),  // ISO 8601 format
                ["updated_at"] = Updated_at.ToString("o"),  // ISO 8601 format
                ["is_customizable"] = Is_customizable
            };
        }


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
            List<Stop> otherOrderedStopsList = other.GetAllStops();
            if(OrderedStopsList.Count != otherOrderedStopsList.Count)
            {
                return false;
            }
            for(int i = 0; i < OrderedStopsList.Count; i++)
            {
                if(!OrderedStopsList[i].Equals(otherOrderedStopsList[i]))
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
            for(int i = 0; i < OrderedStopsList.Count; i++)
            {
                hash ^= OrderedStopsList[i].GetHashCode();
            }
            return hash;
        }
    }
}