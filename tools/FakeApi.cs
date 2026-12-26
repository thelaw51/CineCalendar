#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false

// A stand-in for showtimes-api.com with made-up listings, so development and container tests cost no real requests.
//   dotnet run tools/FakeApi.cs                 serves http://localhost:5239/v5
//   dotnet run tools/FakeApi.cs -- fail=500     answers every request with that status (try 401, 429, 500)
using System.Globalization;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();
app.Urls.Add("http://0.0.0.0:5239");
var fail = args.FirstOrDefault(a => a.StartsWith("fail=", StringComparison.Ordinal)) is { } f ? int.Parse(f[5..], CultureInfo.InvariantCulture) : 0;
var sent = 0;

(int Id, string Title, int? Runtime, string Audio, int Days)[] films =
[
    (1, "The Lighthouse Heist", 150, "eng", 20), (2, "Penguins in Space 3: The Long Waddle Home", 98, "eng", 13), (3, "Monsoon Letters", 197, "hin", 10),
    (4, "Ghost Train to Penzance", 116, "eng", 13), (5, "A Very Small Dragon", 81, "eng", 8), (6, "Midnight on the Pier", 126, "eng", 13),
    (7, "The Clockmaker's Daughter", 111, "eng", 9), (8, "Opera Live 2026/27: The Marriage of the Example, Recorded at a Theatre With a Very Long Name", 210, "ita", 1),
];
(int Id, string Name, string Address, bool Closed)[] cinemas =
[
    (92, "Weston Supermare", "1 Example Walk, Weston-super-Mare, AB1 2CD", false), (58, "The O2", "2 Example Way, London, AB2 3CD", false),
    (98, "Yeovil", "4 Example Road, Yeovil, AB4 5CD", false), (7, "Oldtown", "Closed Street, Oldtown, AB3 4CD", true),
    .. Enumerable.Range(200, 70).Select(i => (i, $"Exampletown {i}", $"{i} High Street, Exampletown, AB{i} 1CD", false)),
];

app.Use(async (context, next) =>
{
    Console.WriteLine($"{++sent} {context.Request.Path}{context.Request.QueryString}");
    context.Response.Headers["X-RateLimit-Remaining"] = Math.Max(0, 200 - sent).ToString(CultureInfo.InvariantCulture);
    if (fail > 0)
    {
        context.Response.StatusCode = fail;
        context.Response.Headers.RetryAfter = "86400";
        return;
    }

    await next();
});
app.MapGet("/v5/chains/cineworld/cinemas", (int per_page, int? cursor) =>
    Page([.. cinemas.Select(c => new { c.Id, c.Name, c.Address, c.Closed })], per_page, cursor));
app.MapGet("/v5/films", (int per_page, int? cursor) => Page([.. films.Select(x => new { x.Id, x.Title, x.Runtime })], per_page, cursor));
app.MapGet("/v5/showtimes", (int cinema_id, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "from")] DateOnly first, int per_page, int? cursor) =>
{
    var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    var showings =
        from day in Enumerable.Range(0, 21)
        from film in films
        where film.Days > 1 ? day < film.Days : day == 17
        from slot in Enumerable.Range(0, film.Days > 1 ? 4 : 1)
        let local = first.AddDays(day).ToDateTime(new TimeOnly(10, 0)).AddMinutes((film.Id * 25) + (slot * 190))
        let starts = new DateTimeOffset(local, london.GetUtcOffset(local))
        where starts > DateTimeOffset.UtcNow
        orderby starts
        select new
        {
            Id = (cinema_id * 100000L) + (first.AddDays(day).DayNumber % 1000 * 100) + (film.Id * 10) + slot,
            CinemaId = cinema_id,
            FilmIds = new[] { film.Id },
            StartsAt = starts,
            SoldOut = film.Id == 4 && slot == 3,
            BookingLink = $"https://example.com/book/{cinema_id}-{day}-{film.Id}-{slot}",
            Auditorium = film.Id.ToString(CultureInfo.InvariantCulture),
            AudioLanguages = new[] { film.Audio },
            SubtitleLanguages = film.Audio == "eng" ? Array.Empty<string>() : ["eng"],
        };
    return Page([.. showings], per_page, cursor);
});
app.Run();

static object Page<T>(T[] all, int size, int? cursor)
{
    var start = cursor ?? 0;
    return new { Meta = new { PerPage = size, TotalCount = all.Length, NextCursor = start + size < all.Length ? $"{start + size}" : null }, Data = all.Skip(start).Take(size) };
}
