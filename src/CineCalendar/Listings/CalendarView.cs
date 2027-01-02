using System.Globalization;

namespace CineCalendar.Listings;

/// <summary>What the calendar page is showing. All of it lives in the address, so every control is a plain link.</summary>
public sealed record CalendarView(DateOnly Month, DateOnly? Day, bool Evening)
{
    /// <summary>
    /// Reads the query string. Bad or missing values fall back to today, and past days and months can't be opened.
    /// A month other than the selected day's shows its calendar with no day chosen.
    /// </summary>
    public static CalendarView Parse(string? month, string? day, string? evening, DateOnly today)
    {
        DateOnly? selected = DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d >= today && d <= today.AddYears(1)
            ? d
            : null;
        var thisMonth = FirstOf(today);
        var shown = DateOnly.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) && m >= thisMonth && m <= thisMonth.AddYears(1)
            ? m
            : FirstOf(selected ?? today);
        if (selected is { } s && FirstOf(s) != shown)
        {
            selected = null;
        }

        return new CalendarView(shown, selected ?? (shown == thisMonth ? today : null), evening == "1");
    }

    /// <summary>For the dates in the calendar. Opens at the top of the page, so the calendar stays in view.</summary>
    public string DayLink(DateOnly day) => $"/?day={day:yyyy-MM-dd}{EveningPart}";

    /// <summary>For the previous and next day links above the films. Stays at the film list.</summary>
    public string DayFilmsLink(DateOnly day) => DayLink(day) + "#films";

    public string MonthLink(int offset) => $"/?month={Month.AddMonths(offset):yyyy-MM}{EveningPart}";

    public string EveningLink =>
        (Day is { } day ? $"/?day={day:yyyy-MM-dd}" : $"/?month={Month:yyyy-MM}") + (Evening ? "" : "&evening=1") + "#films";

    /// <summary>
    /// The days to draw: whole weeks, Monday first, with null for cells outside the month. Weeks that are over are left
    /// out, which keeps the films near the top of the screen late in the month.
    /// </summary>
    public IEnumerable<DateOnly?> Cells(DateOnly today)
    {
        var lead = ((int)Month.DayOfWeek + 6) % 7;
        var days = DateTime.DaysInMonth(Month.Year, Month.Month);
        var total = (int)Math.Ceiling((lead + days) / 7.0) * 7;
        return Enumerable.Range(0, total).Select(i => i >= lead && i < lead + days ? Month.AddDays(i - lead) : (DateOnly?)null)
            .Chunk(7)
            .Where(week => week.Max() >= today)
            .SelectMany(week => week);
    }

    public static DateOnly FirstOf(DateOnly day) => new(day.Year, day.Month, 1);

    private string EveningPart => Evening ? "&evening=1" : "";
}
