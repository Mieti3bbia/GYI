namespace GYI.src.enumerations
{
    /// <summary>
    /// The publication status of a data model.
    /// </summary>
    public enum PublicationStatusEnum
    {
        /// <summary>The status could not be read from the database.</summary>
        Unknown,

        /// <summary>An operator proposed the model and it awaits editor approval.</summary>
        Proposed,

        /// <summary>An editor approved the model and it is available.</summary>
        Accepted,

        /// <summary>The owner withdrew the proposal from publication.</summary>
        Withdrawn
    }
}
