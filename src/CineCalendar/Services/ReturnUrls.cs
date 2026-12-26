namespace CineCalendar.Services;

/// <summary>Keeps redirects after sign-in on this site.</summary>
public static class ReturnUrls
{
    /// <summary>The URL if it's a path on this site, otherwise the home page.</summary>
    public static string LocalOrHome(string? url) =>
        url is ['/', ..] && url is not ['/', '/' or '\\', ..] && !url.Any(char.IsControl) ? url : "/";
}
