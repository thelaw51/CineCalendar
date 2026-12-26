namespace CineCalendar.Showtimes;

/// <summary>Settings for showtimes-api.com, from the <c>Showtimes</c> section.</summary>
public sealed class ShowtimesOptions
{
    public const string Section = "Showtimes";

    /// <summary>From user-secrets or the <c>Showtimes__ApiToken</c> environment variable. Never from a committed file.</summary>
    public string? ApiToken { get; set; }

    public string BaseUrl { get; set; } = "https://api.showtimes-api.com/v5/";

    /// <summary>Shown until a browser picks a cinema, and refreshed ahead of every other. 92 is Weston-super-Mare.</summary>
    public int DefaultCinemaId { get; set; } = 92;

    public bool HasToken => !string.IsNullOrWhiteSpace(ApiToken);
}
