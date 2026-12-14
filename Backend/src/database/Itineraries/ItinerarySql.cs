using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;

namespace FYI.Managers.Database;

/// <summary>Visibility rules shared by the public catalog, editor details and source selection for a copy.</summary>
internal static class ItinerarySql
{
    internal const string Pending = "pending";
    internal const string Confirmed = "confirmed";

    // A null editor is the public scope. An authenticated editor sees only their own drafts and publications.
    internal const string VisibleItinerary = """
        ((i.status = @confirmed AND @editor IS NULL)
         OR (i.created_by = @editor AND i.status IN (@pending, @confirmed)))
        """;

    internal static void AddVisibility(NpgsqlCommand command, Guid? editor)
    {
        command.Parameters.AddWithValue("editor", NpgsqlDbType.Uuid, (object?)editor ?? DBNull.Value);
        command.Parameters.AddWithValue("pending", Pending);
        command.Parameters.AddWithValue("confirmed", Confirmed);
    }

    internal static ItineraryStatus ReadItineraryStatus(NpgsqlDataReader reader, int column) =>
        Enum.Parse<ItineraryStatus>(reader.GetString(column), ignoreCase: true);
}
