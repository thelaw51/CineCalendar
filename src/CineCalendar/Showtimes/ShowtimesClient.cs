using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.Options;

namespace CineCalendar.Showtimes;

/// <summary>
/// The only code that calls showtimes-api.com. Every request is logged against the quota first and spaced to stay
/// under one a second. Only the sync uses this; pages read SQLite.
/// </summary>
public sealed class ShowtimesClient(HttpClient http, RequestQuota quota, IOptionsMonitor<ShowtimesOptions> options, TimeProvider time)
{
    public const string ChainId = "cineworld";
    public const int PageSize = 50;

    /// <summary>Far above the largest cinema (about 22), so it only stops a cursor that never ends.</summary>
    private const int MaxPages = 60;

    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private DateTimeOffset _nextSend;

    public Task<List<ApiCinema>> GetCinemasAsync(CancellationToken cancellationToken) =>
        GetAllAsync<ApiCinema>($"chains/{ChainId}/cinemas?country=GB", cinemaId: null, checkSize: null, cancellationToken);

    /// <summary>
    /// Every showing from <paramref name="from"/> on, as far ahead as the cinema has published.
    /// <paramref name="checkSize"/> gets the total page count after the first page, and can throw to stop there.
    /// </summary>
    public Task<List<ApiShowtime>> GetShowtimesAsync(int cinemaId, DateOnly from, Action<int> checkSize, CancellationToken cancellationToken) =>
        GetAllAsync<ApiShowtime>($"showtimes?country=GB&cinema_id={cinemaId}&from={from:yyyy-MM-dd}", cinemaId, checkSize, cancellationToken);

    public Task<List<ApiFilm>> GetFilmsAsync(int cinemaId, CancellationToken cancellationToken) =>
        GetAllAsync<ApiFilm>($"films?country=GB&cinema_id={cinemaId}", cinemaId, checkSize: null, cancellationToken);

    private async Task<List<T>> GetAllAsync<T>(string path, int? cinemaId, Action<int>? checkSize, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        string? cursor = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            var url = $"{path}&per_page={PageSize}" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var result = await GetPageAsync<T>(url, cinemaId, cancellationToken);
            items.AddRange(result.Data);

            if (page == 1 && result.Meta.TotalCount is { } total)
            {
                checkSize?.Invoke((int)Math.Ceiling(total / (double)(result.Meta.PerPage ?? PageSize)));
            }

            if (string.IsNullOrEmpty(result.Meta.NextCursor))
            {
                return items;
            }

            if (result.Meta.NextCursor == cursor)
            {
                break;
            }

            cursor = result.Meta.NextCursor;
        }

        throw new ShowtimesException("showtimes-api.com kept sending pages without reaching the end.");
    }

    private async Task<ApiPage<T>> GetPageAsync<T>(string url, int? cinemaId, CancellationToken cancellationToken)
    {
        var wait = _nextSend - time.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, time, cancellationToken);
        }

        var logged = await quota.StartAsync(url.Split('?')[0], cinemaId, cancellationToken);
        _nextSend = time.GetUtcNow() + Spacing;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.CurrentValue.ApiToken?.Trim());
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            await quota.FinishAsync(logged, response, cancellationToken);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    var page = await response.Content.ReadFromJsonAsync<ApiPage<T>>(Json, cancellationToken);
                    return page is { Data: not null, Meta: not null }
                        ? page
                        : throw new ShowtimesException("showtimes-api.com sent an answer the app couldn't read.");
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    throw new TokenRejectedException();
                case HttpStatusCode.TooManyRequests:
                    throw new QuotaExceededException();
                default:
                    throw new ShowtimesException($"showtimes-api.com answered with an error (HTTP {(int)response.StatusCode}).");
            }
        }
        catch (JsonException e)
        {
            throw new ShowtimesException("showtimes-api.com sent an answer the app couldn't read.", e);
        }
        catch (HttpRequestException e)
        {
            throw new ShowtimesException("showtimes-api.com couldn't be reached.", e);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ShowtimesException("showtimes-api.com took too long to answer.", e);
        }
    }
}
