namespace CineCalendar.Data;

/// <summary>One call to the API. The rows from the last 7 days are what the quota is measured against.</summary>
public class ApiRequest
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Written before the request goes out, so a crash can only ever over-count.</summary>
    public DateTime SentAt { get; set; }

    public required string Endpoint { get; set; }
    public int? CinemaId { get; set; }

    /// <summary>Null if no response arrived.</summary>
    public int? StatusCode { get; set; }

    /// <summary>The API's own count of what's left, which includes requests made from anywhere else on the account.</summary>
    public int? Remaining { get; set; }

    /// <summary>Set when the API says the quota is spent, or nearly.</summary>
    public DateTime? BlockedUntil { get; set; }
}
