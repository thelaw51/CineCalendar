namespace CineCalendar.Data;

/// <summary>A film's title and runtime. The key is the API's own ID.</summary>
public class Film
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public int? RuntimeMinutes { get; set; }
    public DateTime UpdatedAt { get; set; }
}
