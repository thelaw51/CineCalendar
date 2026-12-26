namespace CineCalendar.Data;

/// <summary>Settings changed from inside the app. There is exactly one row, or none until something is changed.</summary>
public class AppSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public SignInMode SignInMode { get; set; }
}

/// <summary>Who the app lets in. Stored, so never renumber.</summary>
public enum SignInMode
{
    /// <summary>A password, or Pocket ID if it's configured.</summary>
    PasswordOrExternal = 0,

    /// <summary>Pocket ID only. Falls back to passwords if its configuration is removed.</summary>
    ExternalOnly = 1,

    /// <summary>No sign-in, for when something in front of the app, such as Cloudflare Access, already does it.</summary>
    Off = 2,
}
