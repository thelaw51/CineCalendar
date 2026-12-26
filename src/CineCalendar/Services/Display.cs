using System.Collections.Frozen;
using System.Globalization;

namespace CineCalendar.Services;

/// <summary>How dates, times and names are written in the UI. Fixed to British English, whatever the server's culture.</summary>
public static class Display
{
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>ISO 639-3 code to English name, from the .NET culture data.</summary>
    private static readonly FrozenDictionary<string, string> Languages = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
        .Where(c => c.ThreeLetterISOLanguageName.Length == 3 && c.Parent.Equals(CultureInfo.InvariantCulture))
        .GroupBy(c => c.ThreeLetterISOLanguageName)
        .ToFrozenDictionary(g => g.Key, g => g.First().EnglishName, StringComparer.OrdinalIgnoreCase);

    /// <summary>7:40pm</summary>
    public static string Time(TimeOnly time) =>
        time.ToString("h:mm", CultureInfo.InvariantCulture) + (time.Hour < 12 ? "am" : "pm");

    /// <summary>Sunday 27 December</summary>
    public static string LongDay(DateOnly day) => day.ToString("dddd d MMMM", British);

    /// <summary>Sun 27 Dec</summary>
    public static string ShortDay(DateOnly day) => day.ToString("ddd d MMM", British);

    /// <summary>December 2026</summary>
    public static string Month(DateOnly month) => month.ToString("MMMM yyyy", British);

    /// <summary>"today at 6:01am" or "Fri 25 Dec at 6:01am", in UK time.</summary>
    public static string DayAndTime(DateTime utc, DateOnly today)
    {
        var local = UkClock.ToLocal(utc);
        var day = DateOnly.FromDateTime(local);
        var name = (day.DayNumber - today.DayNumber) switch
        {
            0 => "today",
            1 => "tomorrow",
            -1 => "yesterday",
            _ => ShortDay(day),
        };
        return $"{name} at {Time(TimeOnly.FromDateTime(local))}";
    }

    /// <summary>2h 30m</summary>
    public static string Runtime(int minutes) => minutes < 60 ? $"{minutes}m" : minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes / 60}h {minutes % 60}m";

    /// <summary>"Screen 6" for a bare number, or the cinema's own name for the screen.</summary>
    public static string Screen(string auditorium) => auditorium.All(char.IsDigit) ? $"Screen {auditorium}" : auditorium;

    public static string Films(int count) => count == 1 ? "1 film" : $"{count} films";

    public static string LanguageNames(IEnumerable<string> codes) =>
        string.Join(", ", codes.Select(c => Languages.TryGetValue(c, out var name) ? name : c));
}
