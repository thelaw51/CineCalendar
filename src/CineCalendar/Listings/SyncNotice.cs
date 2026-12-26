using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using CineCalendar.Data;
using CineCalendar.Services;
using CineCalendar.Showtimes;

namespace CineCalendar.Listings;

public enum NoticeLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Something to tell the person about the listings. <paramref name="Reload"/> means an answer is seconds away.</summary>
public sealed record SyncNotice(NoticeLevel Level, string Text, bool Reload = false);

/// <summary>Turns stored sync state into one plain message, or none when all is well.</summary>
public sealed class SyncNotices(IDbContextFactory<AppDbContext> databases, RequestQuota quota, IOptionsMonitor<ShowtimesOptions> options, UkClock clock)
{
    /// <summary>A first fetch takes up to 30 seconds. After this the page stops reloading itself.</summary>
    private static readonly TimeSpan FirstFetchPatience = TimeSpan.FromMinutes(3);

    public async Task<SyncNotice?> GetAsync(Cinema? cinema, CancellationToken cancellationToken = default)
    {
        var older = cinema?.ListingsUpdatedAt is null ? "" : " You're seeing the last listings that arrived.";
        if (!options.CurrentValue.HasToken)
        {
            return new(NoticeLevel.Error, "No API token is set, so listings can't update. Set Showtimes__ApiToken and restart the app." + older);
        }

        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var state = await db.SyncStates.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SyncState.SingletonId, cancellationToken);
        if (state?.TokenRejectedUntil is not null)
        {
            return new(NoticeLevel.Error, "showtimes-api.com rejected the API token. Check Showtimes__ApiToken and restart the app." + older);
        }

        var allowance = await quota.GetStatusAsync(cancellationToken);
        var current = cinema?.ListingsUpdatedAt >= clock.LastRefreshPoint();
        if (allowance.Available == 0 && !current)
        {
            var when = allowance.FreesUpAt is { } at ? $" More are allowed from {Display.DayAndTime(at, clock.Today)}." : "";
            return new(NoticeLevel.Warning, $"This week's API requests are used up.{when}{older}");
        }

        if (cinema is null)
        {
            return state?.CinemaListProblem is { } problem
                ? new(NoticeLevel.Error, $"The cinema list couldn't be fetched. {problem} {Retry(state.CinemaListNextAttemptAt)}")
                : new(NoticeLevel.Info, "Fetching the list of cinemas for the first time.", Reload: true);
        }

        return cinema.Problem switch
        {
            SyncProblem.Failed => new(NoticeLevel.Error, $"The last update failed. {cinema.ProblemDetail} {Retry(cinema.NextAttemptAt)}{older}"),
            SyncProblem.WaitingForQuota => new(NoticeLevel.Warning,
                $"Waiting for enough API requests to update {cinema.Name}. Bigger cinemas can wait a day or more.{older}"),
            _ when cinema.ListingsUpdatedAt is null => cinema.LastViewedAt > clock.UtcNow - FirstFetchPatience
                ? new(NoticeLevel.Info, $"Fetching listings for {cinema.Name}. This takes up to 30 seconds.", Reload: true)
                : new(NoticeLevel.Warning, $"Listings for {cinema.Name} haven't arrived yet. {Retry(cinema.NextAttemptAt)}"),
            _ => null,
        };
    }

    private string Retry(DateTime? at) =>
        at > clock.UtcNow ? $"Trying again {Display.DayAndTime(at.Value, clock.Today)}." : "Trying again within a minute.";
}
