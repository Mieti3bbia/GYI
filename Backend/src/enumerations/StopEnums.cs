namespace GYI.src.enumerations
{
    /// <summary>
    /// The kind of a stop within an itinerary.
    /// </summary>
    public enum StopTypeEnum
    {
        /// <summary>The stop is fixed by the editor and cannot be removed by a tourist.</summary>
        Fixed,

        /// <summary>The stop is optional and can be added or removed by a tourist.</summary>
        Facultative
    }
}
