namespace CineCalendar.Services;

/// <summary>The current time in the UK, whatever time zone the container runs in.</summary>
public sealed class UkClock(TimeProvider time)
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    /// <summary>Listings refresh once a day, after this time.</summary>
    public static readonly TimeOnly DailyRefresh = new(6, 0);

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;
    public DateTime Now => ToLocal(UtcNow);
    public DateOnly Today => DateOnly.FromDateTime(Now);

    public static DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, London);

    /// <summary>The latest 6am that has passed, in UTC. Listings older than this are due.</summary>
    public DateTime LastRefreshPoint()
    {
        var now = Now;
        var day = TimeOnly.FromDateTime(now) >= DailyRefresh ? Today : Today.AddDays(-1);
        return TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(DailyRefresh), London);
    }
}
