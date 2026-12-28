using GYI.src.dataModels;
using GYI.src.enumerations;

namespace tests.Models;

/// <summary>US12. Use exact instants so the inclusive deadline is testable down to a single tick.</summary>
[TestClass]
public sealed class PlannedVisitTests
{
    private static readonly EconomicStopVariant Tour = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        "Museo", "Visita", 43, 13, 0, PricingType.Free, CancellationDeadlineHours: 24);
    private static readonly DateTimeOffset Start = new(2030, 7, 7, 10, 0, 0, TimeSpan.FromHours(2));

    [TestMethod]
    [DataRow(-1, "Cancellation still possible")]
    [DataRow(0, "Cancellation still possible")]
    [DataRow(1, "Cancellation deadline expired")]
    public void ExpiryIsInclusive(int ticks, string status)
    {
        var expiry = Start.AddDays(-1);
        var visit = PlannedVisit.Calculate(Tour, Start, expiry.AddTicks(ticks));
        Assert.AreEqual(expiry, visit.CancellationExpiry);
        Assert.AreEqual(status, visit.CancellationStatus);
    }

    [TestMethod]
    public void ZeroMeansUntilTheStartAndNoTermAlwaysAllowsCancellation()
    {
        var zero = Tour with { CancellationDeadlineHours = 0 };
        Assert.AreEqual(Start, PlannedVisit.Calculate(zero, Start, Start).CancellationExpiry);
        Assert.AreEqual(PlannedVisit.Possible, PlannedVisit.Calculate(zero, Start, Start).CancellationStatus);
        Assert.AreEqual(PlannedVisit.Expired, PlannedVisit.Calculate(zero, Start, Start.AddTicks(1)).CancellationStatus);
        var noTerm = Tour with { CancellationDeadlineHours = null };
        foreach (var date in new DateTimeOffset?[] { null, Start })
        {
            var visit = PlannedVisit.Calculate(noTerm, date, Start.AddDays(1));
            Assert.IsNull(visit.CancellationExpiry);
            Assert.AreEqual(PlannedVisit.Possible, visit.CancellationStatus);
        }
        var undated = PlannedVisit.Calculate(Tour, null, Start);
        Assert.IsNull(undated.CancellationStatus);
        Assert.IsNull(undated.CancellationExpiry);
    }

    [TestMethod]
    [DataRow(3, 31, 2, 9, 1)]
    [DataRow(10, 27, 1, 11, 2)]
    public void TwentyFourElapsedHoursCanCrossTheChangeOfClock(int month, int day, int offset,
        int expectedHour, int expectedOffset)
    {
        var start = new DateTimeOffset(2030, month, day, 10, 0, 0, TimeSpan.FromHours(offset));
        var visit = PlannedVisit.Calculate(Tour, start, start.AddDays(-2));
        var expiry = visit.CancellationExpiry!.Value;
        Assert.AreEqual(TimeSpan.FromHours(24), start - expiry);
        Assert.AreEqual(expectedHour, expiry.Hour);
        Assert.AreEqual(TimeSpan.FromHours(expectedOffset), expiry.Offset);
    }

    [TestMethod]
    public void LongestValidOperatorDeadlineIsExpiredWithoutOverflow()
    {
        var visit = PlannedVisit.Calculate(Tour with { CancellationDeadlineHours = int.MaxValue },
            Start, Start.AddDays(-1));
        Assert.AreEqual(PlannedVisit.Expired, visit.CancellationStatus);
        Assert.AreEqual(Start.ToUnixTimeMilliseconds() - int.MaxValue * 3_600_000L,
            visit.CancellationExpiryUnixMilliseconds);
    }

    [TestMethod]
    public void AvailabilityUsesLocalWeekdayAndStartOnly()
    {
        var tour = Tour with { Availability = [new(7, "00:00", "01:00")], DurationMinutes = 90 };
        var utcSaturday = new DateTimeOffset(2030, 7, 6, 22, 0, 0, TimeSpan.Zero);
        Assert.IsTrue(PlannedVisit.IsAvailable(tour, utcSaturday));
        Assert.IsTrue(PlannedVisit.IsAvailable(tour, utcSaturday.AddMinutes(59)));
        Assert.IsFalse(PlannedVisit.IsAvailable(tour, utcSaturday.AddHours(1)));
        Assert.IsFalse(PlannedVisit.IsAvailable(tour, utcSaturday.AddDays(1)));
        Assert.IsFalse(PlannedVisit.IsAvailable(tour with { Availability = [] }, Start));
        Assert.IsTrue(PlannedVisit.IsAvailable(Tour, Start));
    }
}
