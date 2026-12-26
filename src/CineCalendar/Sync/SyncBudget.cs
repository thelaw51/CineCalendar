using CineCalendar.Data;

namespace CineCalendar.Sync;

/// <summary>
/// Shares the weekly requests between cinemas. The default cinema's daily refresh is protected: other cinemas can only
/// spend what it won't need.
/// </summary>
public static class SyncBudget
{
    /// <summary>Used until a cinema has been synced once. A bigger one is caught after its first page.</summary>
    public const int UnknownCost = 10;

    /// <summary>The weekly cinema list is 100 rows, so 2 pages, and 3 if Cineworld opens a few more.</summary>
    public const int CinemaListCost = 3;

    /// <summary>How long to wait after this many failures in a row: 1 hour, then 2, 4 and so on, up to a day.</summary>
    public static TimeSpan RetryDelay(int failures) => TimeSpan.FromHours(Math.Min(24, Math.Pow(2, Math.Clamp(failures, 1, 6) - 1)));

    /// <summary>
    /// Requests to hold back from other cinemas. In a rolling window, each request the default cinema already made
    /// comes free again in time for its own later refresh, so only the shortfall needs holding.
    /// </summary>
    public static int Reserve(Cinema? defaultCinema, bool defaultIsActive, int usedByDefault, int usedByCinemaList)
    {
        var list = Math.Max(0, CinemaListCost - usedByCinemaList);
        return defaultCinema is null || !defaultIsActive
            ? list
            : list + Math.Max(0, (7 * (defaultCinema.SyncCost ?? UnknownCost)) - usedByDefault);
    }

    /// <summary>New picks first, since someone is waiting. Then the default cinema, then the stalest.</summary>
    public static IEnumerable<Cinema> Order(IEnumerable<Cinema> due, int defaultCinemaId) =>
        due.OrderByDescending(c => c.ListingsUpdatedAt is null)
            .ThenByDescending(c => c.Id == defaultCinemaId)
            .ThenBy(c => c.ListingsUpdatedAt)
            .ThenByDescending(c => c.LastViewedAt);
}
