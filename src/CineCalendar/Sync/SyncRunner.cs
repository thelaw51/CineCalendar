using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using CineCalendar.Data;
using CineCalendar.Services;
using CineCalendar.Showtimes;

namespace CineCalendar.Sync;

/// <summary>
/// Decides what is due and fetches it. Everything for a cinema is fetched before any stored listing is touched, so a
/// failure leaves the old listings in place.
/// </summary>
public sealed partial class SyncRunner(
    IDbContextFactory<AppDbContext> databases,
    ShowtimesClient client,
    RequestQuota quota,
    UkClock clock,
    IOptionsMonitor<ShowtimesOptions> options,
    ILogger<SyncRunner> logger)
{
    public static readonly TimeSpan ActiveFor = TimeSpan.FromDays(14);
    public static readonly TimeSpan CinemaListAge = TimeSpan.FromDays(7);
    public static readonly TimeSpan FilmAge = TimeSpan.FromDays(7);

    /// <summary>Runs every job that is due and affordable, one at a time, then returns.</summary>
    public async Task RunDueAsync(CancellationToken cancellationToken)
    {
        // Each job either succeeds or sets a later attempt time, so this ends.
        while (options.CurrentValue.HasToken && await RunNextAsync(cancellationToken))
        {
        }
    }

    /// <summary>Runs one job. False when there is nothing to do now.</summary>
    private async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var state = await GetStateAsync(db, cancellationToken);
        var now = clock.UtcNow;
        if (state.RejectedTokenFingerprint is { } rejected && rejected != TokenFingerprint())
        {
            // A different token now, so what happened to the last one says nothing about it.
            ClearTokenRejection(state);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (state.TokenRejectedUntil > now)
        {
            return false;
        }

        var available = (await quota.GetStatusAsync(cancellationToken)).Available;
        if ((state.CinemaListUpdatedAt is null || state.CinemaListUpdatedAt < now - CinemaListAge) && !(state.CinemaListNextAttemptAt > now)
            && available >= SyncBudget.CinemaListCost)
        {
            await SyncCinemaListAsync(db, state, cancellationToken);
            return true;
        }

        var refreshPoint = clock.LastRefreshPoint();
        var activeSince = now - ActiveFor;
        var due = await db.Cinemas
            .Where(c => !c.Closed && c.LastViewedAt > activeSince
                && (c.ListingsUpdatedAt == null || c.ListingsUpdatedAt < refreshPoint)
                && (c.NextAttemptAt == null || c.NextAttemptAt <= now))
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return false;
        }

        var defaultId = options.CurrentValue.DefaultCinemaId;
        var defaultCinema = await db.Cinemas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == defaultId, cancellationToken);
        var reserve = SyncBudget.Reserve(
            defaultCinema,
            defaultCinema is { Closed: false } && defaultCinema.LastViewedAt > activeSince,
            await quota.CountAsync(defaultId, cancellationToken),
            await quota.CountAsync(null, cancellationToken));

        var saving = false;
        foreach (var cinema in SyncBudget.Order(due, defaultId))
        {
            var isDefault = cinema.Id == defaultId;
            var budget = isDefault ? available : available - reserve;
            if (budget >= (cinema.SyncCost ?? SyncBudget.UnknownCost) && (isDefault || !saving))
            {
                await SyncCinemaAsync(db, state, cinema, budget, cancellationToken);
                return true;
            }

            // Smaller cinemas behind this one wait too, or they'd spend each request as it came free and it would never go.
            saving |= !isDefault;
            cinema.Problem = SyncProblem.WaitingForQuota;
            cinema.ProblemDetail = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        return false;
    }

    private async Task SyncCinemaListAsync(AppDbContext db, SyncState state, CancellationToken cancellationToken)
    {
        state.CinemaListNextAttemptAt = clock.UtcNow + SyncBudget.RetryDelay(++state.CinemaListFailedAttempts);
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            var fetched = (await client.GetCinemasAsync(cancellationToken)).DistinctBy(c => c.Id).ToList();
            if (fetched.Count == 0)
            {
                throw new ShowtimesException("showtimes-api.com returned no cinemas.");
            }

            var stored = await db.Cinemas.ToDictionaryAsync(c => c.Id, cancellationToken);
            foreach (var item in fetched)
            {
                if (!stored.Remove(item.Id, out var cinema))
                {
                    // Fetch the default cinema's listings on a new install, before anyone opens the app.
                    var firstRun = state.CinemaListUpdatedAt is null && item.Id == options.CurrentValue.DefaultCinemaId;
                    cinema = new Cinema { Id = item.Id, Name = item.Name, LastViewedAt = firstRun ? clock.UtcNow : null };
                    db.Cinemas.Add(cinema);
                }

                cinema.Name = item.Name;
                cinema.Address = item.Address ?? "";
                cinema.Closed = item.Closed;
            }

            // What's left is no longer in the list.
            foreach (var missing in stored.Values)
            {
                missing.Closed = true;
            }

            state.CinemaListUpdatedAt = clock.UtcNow;
            state.CinemaListNextAttemptAt = null;
            state.CinemaListFailedAttempts = 0;
            state.CinemaListProblem = null;
            ClearTokenRejection(state);
            await db.SaveChangesAsync(cancellationToken);
            LogCinemaList(fetched.Count);
        }
        catch (ShowtimesException e)
        {
            if (NoteTokenRejection(state, e))
            {
                (state.CinemaListNextAttemptAt, state.CinemaListFailedAttempts) = (null, 0);
            }

            state.CinemaListProblem = e.Message;
            await db.SaveChangesAsync(cancellationToken);
            LogCinemaListFailed(e);
        }
    }

    private async Task SyncCinemaAsync(AppDbContext db, SyncState state, Cinema cinema, int budget, CancellationToken cancellationToken)
    {
        // Claimed first: if the process dies mid-sync, the restart waits instead of spending the same requests again.
        cinema.NextAttemptAt = clock.UtcNow + SyncBudget.RetryDelay(++cinema.FailedAttempts);
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            var startedAt = clock.UtcNow;
            var showtimes = await client.GetShowtimesAsync(cinema.Id, clock.Today, pages =>
            {
                cinema.SyncCost = pages + 1;
                if (cinema.SyncCost > budget)
                {
                    throw new QuotaExceededException();
                }
            }, cancellationToken);

            var films = await FetchFilmsIfNeededAsync(db, cinema.Id, showtimes, cancellationToken);
            await ReplaceListingsAsync(db, state, cinema, showtimes, films, startedAt, cancellationToken);
            LogListings(cinema.Name, showtimes.Count);
        }
        catch (ShowtimesException e)
        {
            if (NoteTokenRejection(state, e))
            {
                (cinema.NextAttemptAt, cinema.FailedAttempts) = (null, 0);
            }

            if (e is QuotaExceededException)
            {
                // Not a fault, so no growing wait. The cost is known now, so checking again is free.
                (cinema.NextAttemptAt, cinema.FailedAttempts) = (clock.UtcNow + SyncBudget.RetryDelay(1), 0);
            }

            cinema.Problem = e is QuotaExceededException ? SyncProblem.WaitingForQuota : SyncProblem.Failed;
            cinema.ProblemDetail = e.Message;
            await db.SaveChangesAsync(cancellationToken);
            LogListingsFailed(cinema.Name, e);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Such as a full disk. This context may hold the changes that just failed, so report through a new one.
            await using var fresh = await databases.CreateDbContextAsync(cancellationToken);
            await fresh.Cinemas.Where(c => c.Id == cinema.Id).ExecuteUpdateAsync(set => set
                .SetProperty(c => c.Problem, SyncProblem.Failed)
                .SetProperty(c => c.ProblemDetail, "The app couldn't save the listings. Its log has the details."), cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Skips the call when every title is already known and recent, which saves a request most days. If only this call
    /// fails, the showings are still worth having: throwing them away would mean paying for them again.
    /// </summary>
    private async Task<List<ApiFilm>> FetchFilmsIfNeededAsync(AppDbContext db, int cinemaId, List<ApiShowtime> showtimes, CancellationToken cancellationToken)
    {
        var needed = showtimes.SelectMany(s => s.FilmIds).ToHashSet();
        var freshSince = clock.UtcNow - FilmAge;
        var known = await db.Films.Where(f => f.UpdatedAt > freshSince).Select(f => f.Id).ToListAsync(cancellationToken);
        needed.ExceptWith(known);
        if (needed.Count == 0)
        {
            return [];
        }

        try
        {
            return await client.GetFilmsAsync(cinemaId, cancellationToken);
        }
        catch (ShowtimesException e) when (e is not TokenRejectedException)
        {
            LogFilmsFailed(cinemaId, e);
            return [];
        }
    }

    private async Task ReplaceListingsAsync(
        AppDbContext db, SyncState state, Cinema cinema, List<ApiShowtime> showtimes, List<ApiFilm> films, DateTime startedAt, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var today = clock.Today;
        var stored = db.Showings.Where(s => s.CinemaId == cinema.Id);

        // Far likelier to be a fault at the source than a cinema cancelling everything.
        if (showtimes.Count == 0 && await stored.AnyAsync(s => s.StartsAt > startedAt, cancellationToken))
        {
            throw new ShowtimesException("showtimes-api.com returned no showings for this cinema.");
        }

        // The API drops a showing once it starts. Today's earlier ones are kept, so an afternoon sync doesn't lose them.
        await stored.Where(s => s.LocalDate < today || s.StartsAt >= startedAt).ExecuteDeleteAsync(cancellationToken);
        var kept = await stored.Select(s => s.Id).ToListAsync(cancellationToken);
        db.Showings.AddRange(showtimes
            .Where(s => s.CinemaId == cinema.Id)
            .DistinctBy(s => s.Id)
            .ExceptBy(kept, s => s.Id)
            .Select(ToShowing));

        var storedFilms = await db.Films.ToDictionaryAsync(f => f.Id, cancellationToken);
        foreach (var item in films.DistinctBy(f => f.Id))
        {
            if (!storedFilms.TryGetValue(item.Id, out var film))
            {
                film = new Film { Id = item.Id, Title = item.Title };
                db.Films.Add(film);
            }

            film.Title = item.Title;
            film.RuntimeMinutes = item.Runtime > 0 ? item.Runtime : null;
            film.UpdatedAt = clock.UtcNow;
        }

        cinema.ListingsUpdatedAt = clock.UtcNow;
        cinema.NextAttemptAt = null;
        cinema.FailedAttempts = 0;
        cinema.Problem = SyncProblem.None;
        cinema.ProblemDetail = null;
        ClearTokenRejection(state);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Showing ToShowing(ApiShowtime item) => new()
    {
        Id = item.Id,
        CinemaId = item.CinemaId,
        FilmIds = [.. item.FilmIds],
        StartsAt = item.StartsAt.UtcDateTime,
        LocalDate = DateOnly.FromDateTime(item.StartsAt.DateTime),
        LocalTime = TimeOnly.FromDateTime(item.StartsAt.DateTime),
        Auditorium = string.IsNullOrWhiteSpace(item.Auditorium) ? null : item.Auditorium.Trim(),
        SoldOut = item.SoldOut ?? false,
        BookingLink = Uri.TryCreate(item.BookingLink, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps ? link.AbsoluteUri : null,
        AudioLanguages = [.. item.AudioLanguages ?? []],
        SubtitleLanguages = [.. item.SubtitleLanguages ?? []],
    };

    private static async Task<SyncState> GetStateAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        if (await db.SyncStates.FirstOrDefaultAsync(s => s.Id == SyncState.SingletonId, cancellationToken) is { } state)
        {
            return state;
        }

        state = new SyncState();
        db.SyncStates.Add(state);
        await db.SaveChangesAsync(cancellationToken);
        return state;
    }

    /// <summary>
    /// Pauses everything if the token was refused. The caller then drops its own wait, so a corrected token works at once.
    /// </summary>
    private bool NoteTokenRejection(SyncState state, ShowtimesException e)
    {
        if (e is not TokenRejectedException)
        {
            return false;
        }

        state.TokenRejectedUntil = clock.UtcNow + SyncBudget.RetryDelay(++state.TokenRejections);
        state.RejectedTokenFingerprint = TokenFingerprint();
        return true;
    }

    private static void ClearTokenRejection(SyncState state)
    {
        state.TokenRejectedUntil = null;
        state.TokenRejections = 0;
        state.RejectedTokenFingerprint = null;
    }

    private string TokenFingerprint() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(options.CurrentValue.ApiToken ?? "")))[..8];

    [LoggerMessage(LogLevel.Information, "Cinema list updated: {Count} cinemas")]
    private partial void LogCinemaList(int count);

    [LoggerMessage(LogLevel.Warning, "Cinema list update failed")]
    private partial void LogCinemaListFailed(Exception exception);

    [LoggerMessage(LogLevel.Information, "Listings updated for {Cinema}: {Count} showings")]
    private partial void LogListings(string cinema, int count);

    [LoggerMessage(LogLevel.Warning, "Film titles couldn't be fetched for cinema {CinemaId}; new films have no title until the next refresh")]
    private partial void LogFilmsFailed(int cinemaId, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Listings update failed for {Cinema}; the old listings are kept")]
    private partial void LogListingsFailed(string cinema, Exception exception);
}
