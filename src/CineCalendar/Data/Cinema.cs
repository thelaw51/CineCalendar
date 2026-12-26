namespace CineCalendar.Data;

/// <summary>A Cineworld cinema, with the state of its listings sync. The key is the API's own ID.</summary>
public class Cinema
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string Address { get; set; } = "";
    public bool Closed { get; set; }

    /// <summary>Last time anyone looked at this cinema. Only recently viewed cinemas are refreshed.</summary>
    public DateTime? LastViewedAt { get; set; }

    /// <summary>When the stored listings were fetched. Null until the first sync succeeds.</summary>
    public DateTime? ListingsUpdatedAt { get; set; }

    /// <summary>Not before this time. Set before a sync starts, so a crash can't cause an immediate refetch.</summary>
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>Attempts since the last success. Each one doubles the wait, so a lasting fault can't use up the week's requests.</summary>
    public int FailedAttempts { get; set; }

    /// <summary>What the last full sync cost, used to decide whether the next one fits in the quota.</summary>
    public int? SyncCost { get; set; }

    public SyncProblem Problem { get; set; }

    /// <summary>A message written for the person using the app. Never raw exception text.</summary>
    public string? ProblemDetail { get; set; }
}

/// <summary>Why a cinema's listings aren't current. Stored, so never renumber.</summary>
public enum SyncProblem
{
    None = 0,
    Failed = 1,
    WaitingForQuota = 2,
}
