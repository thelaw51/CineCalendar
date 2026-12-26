using System.Globalization;

namespace CineCalendar.Listings;

/// <summary>Each browser's chosen cinema.</summary>
public static class CinemaCookie
{
    public const string Name = "cinecalendar.cinema";

    /// <summary>The longest browsers allow. It restarts on every visit.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    public static int? Read(HttpContext context) =>
        int.TryParse(context.Request.Cookies[Name], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    public static void Write(HttpContext context, int cinemaId) =>
        context.Response.Cookies.Append(Name, cinemaId.ToString(CultureInfo.InvariantCulture), new CookieOptions
        {
            MaxAge = Lifetime,
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
        });
}
