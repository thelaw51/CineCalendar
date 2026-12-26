using System.Net;

namespace CineCalendar.Tests;

/// <summary>Answers API requests from fixture files, and remembers what was asked.</summary>
internal sealed class FakeShowtimesApi : HttpMessageHandler
{
    public static string Fixtures { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public List<string> Requests { get; } = [];
    public List<string?> Tokens { get; } = [];
    public int? Remaining { get; set; }

    /// <summary>Maps a path and query to JSON. Set per test to change the answers.</summary>
    public Func<string, (HttpStatusCode Status, string Body)> Answer { get; set; } = FromFixtures;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.PathAndQuery;
        Requests.Add(url);
        Tokens.Add(request.Headers.Authorization?.ToString());
        var (status, body) = Answer(url);
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        if (Remaining is { } remaining)
        {
            response.Headers.Add("X-RateLimit-Remaining", $"{remaining}");
            response.Headers.Add("X-RateLimit-Reset", "7200");
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            response.Headers.Add("Retry-After", "259200");
        }

        return Task.FromResult(response);
    }

    public static (HttpStatusCode Status, string Body) FromFixtures(string url)
    {
        var file = url switch
        {
            _ when url.Contains("/chains/cineworld/cinemas") => url.Contains("cursor=cinemas2") ? "cinemas-2.json" : "cinemas-1.json",
            _ when url.Contains("/showtimes") => url.Contains("cursor=show2") ? "showtimes-92-2.json" : "showtimes-92-1.json",
            _ when url.Contains("/films") => "films-92.json",
            _ => throw new InvalidOperationException($"Unexpected request: {url}"),
        };
        return (HttpStatusCode.OK, File.ReadAllText(Path.Combine(Fixtures, file)));
    }

    public static (HttpStatusCode, string) Empty { get; } = (HttpStatusCode.OK, """{"meta":{"per_page":50,"total_count":0,"next_cursor":null},"data":[]}""");
}
