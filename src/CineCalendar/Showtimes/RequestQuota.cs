using Microsoft.EntityFrameworkCore;

using CineCalendar.Data;

namespace CineCalendar.Showtimes;

/// <param name="Used">Requests in the last 7 days, by our log or the API's count, whichever is higher.</param>
/// <param name="Available">How many can still be sent.</param>
/// <param name="FreesUpAt">When the next request is allowed. Only set when none are available.</param>
public sealed record QuotaStatus(int Used, int Available, DateTime? FreesUpAt);

/// <summary>
/// The rolling 7-day allowance, logged in SQLite so a restart can't forget what was spent. The API's own count is
/// followed too when it's lower, since the account may be used from another machine.
/// </summary>
public sealed class RequestQuota(IDbContextFactory<AppDbContext> databases, TimeProvider time)
{
    public const int ApiLimit = 200;
    public const int OwnLimit = 190;
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>
    /// How long the API's count is believed. It goes stale as old requests expire, and trusting a low one forever
    /// would mean never sending the request that would correct it.
    /// </summary>
    private static readonly TimeSpan RemainingIsFresh = TimeSpan.FromHours(24);

    public async Task<QuotaStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var windowStart = now - Window;
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var recent = await db.ApiRequests.AsNoTracking()
            .Where(r => r.SentAt > windowStart)
            .OrderBy(r => r.SentAt)
            .ToListAsync(cancellationToken);

        var available = OwnLimit - recent.Count;
        DateTime? freesUpAt = available > 0 ? null : recent[recent.Count - OwnLimit].SentAt + Window;

        if (recent.LastOrDefault(r => r.Remaining is not null) is { } last)
        {
            if (last.BlockedUntil > now)
            {
                available = 0;
                freesUpAt = freesUpAt > last.BlockedUntil ? freesUpAt : last.BlockedUntil;
            }
            else if (last.BlockedUntil is null && last.SentAt > now - RemainingIsFresh)
            {
                // Bring the count up to date: less what was sent after it, plus what has expired since.
                var sentSince = recent.Count(r => r.SentAt > last.SentAt);
                var countedFrom = last.SentAt - Window;
                var expiredSince = await db.ApiRequests.CountAsync(r => r.SentAt > countedFrom && r.SentAt <= windowStart, cancellationToken);
                available = Math.Min(available, last.Remaining!.Value - (ApiLimit - OwnLimit) - sentSince + expiredSince);

                var countLapses = last.SentAt + RemainingIsFresh;
                var firstExpiry = recent[0].SentAt + Window;
                freesUpAt ??= firstExpiry < countLapses ? firstExpiry : countLapses;
            }
        }

        available = Math.Max(0, available);
        return new QuotaStatus(OwnLimit - available, available, available > 0 ? null : freesUpAt);
    }

    /// <summary>Requests sent in the last 7 days for one cinema, or for the cinema list when null.</summary>
    public async Task<int> CountAsync(int? cinemaId, CancellationToken cancellationToken = default)
    {
        var windowStart = time.GetUtcNow().UtcDateTime - Window;
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        return await db.ApiRequests.CountAsync(r => r.SentAt > windowStart && r.CinemaId == cinemaId, cancellationToken);
    }

    /// <summary>Logs a request that is about to be sent, or refuses it.</summary>
    /// <exception cref="QuotaExceededException">The allowance is spent. Nothing was logged.</exception>
    public async Task<ApiRequest> StartAsync(string endpoint, int? cinemaId, CancellationToken cancellationToken)
    {
        if ((await GetStatusAsync(cancellationToken)).Available <= 0)
        {
            throw new QuotaExceededException();
        }

        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow().UtcDateTime;
        var request = new ApiRequest { SentAt = now, Endpoint = endpoint, CinemaId = cinemaId };
        db.ApiRequests.Add(request);
        await db.SaveChangesAsync(cancellationToken);

        var expired = now - Window - Window;
        await db.ApiRequests.Where(r => r.SentAt < expired).ExecuteDeleteAsync(cancellationToken);
        return request;
    }

    /// <summary>Records the answer, including what the API says is left.</summary>
    public async Task FinishAsync(ApiRequest request, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        request.StatusCode = (int)response.StatusCode;
        request.Remaining = HeaderNumber(response, "X-RateLimit-Remaining");

        if (request.StatusCode == StatusCodes.Status429TooManyRequests)
        {
            // Could be the weekly limit or the per-second one. Retry-After is right for both.
            request.Remaining = 0;
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromHours(1);
            request.BlockedUntil = request.SentAt + (wait > Window ? Window : wait);
        }
        else if (request.Remaining <= ApiLimit - OwnLimit)
        {
            request.BlockedUntil = request.SentAt + TimeSpan.FromSeconds(
                Math.Clamp(HeaderNumber(response, "X-RateLimit-Reset") ?? 3600, 60, Window.TotalSeconds));
        }

        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        db.ApiRequests.Update(request);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static int? HeaderNumber(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && int.TryParse(values.FirstOrDefault(), out var number) ? number : null;
}
