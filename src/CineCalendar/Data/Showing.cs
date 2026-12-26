namespace CineCalendar.Data;

/// <summary>
/// One screening. The cinema's local date and time are stored beside the UTC instant, because pages group and filter
/// by local time and SQLite can't do that arithmetic on an offset.
/// </summary>
public class Showing
{
    public long Id { get; set; }
    public int CinemaId { get; set; }

    /// <summary>Usually one film. A double bill lists each, in billing order.</summary>
    public List<int> FilmIds { get; set; } = [];

    public DateTime StartsAt { get; set; }
    public DateOnly LocalDate { get; set; }
    public TimeOnly LocalTime { get; set; }
    public string? Auditorium { get; set; }
    public bool SoldOut { get; set; }
    public string? BookingLink { get; set; }

    /// <summary>ISO 639-3 codes, such as "eng".</summary>
    public List<string> SubtitleLanguages { get; set; } = [];

    public List<string> AudioLanguages { get; set; } = [];
}
