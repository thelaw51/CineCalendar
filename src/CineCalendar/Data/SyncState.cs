namespace CineCalendar.Data;

/// <summary>Sync state that belongs to no single cinema. There is exactly one row.</summary>
public class SyncState
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public DateTime? CinemaListUpdatedAt { get; set; }
    public DateTime? CinemaListNextAttemptAt { get; set; }
    public int CinemaListFailedAttempts { get; set; }
    public string? CinemaListProblem { get; set; }

    /// <summary>Set when the API rejects the token. Everything stops until then, or until the token changes.</summary>
    public DateTime? TokenRejectedUntil { get; set; }

    public int TokenRejections { get; set; }

    /// <summary>Identifies the rejected token without storing it, so a corrected one is tried straight away.</summary>
    public string? RejectedTokenFingerprint { get; set; }
}
