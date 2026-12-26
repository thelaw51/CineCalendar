using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using CineCalendar.Data;
using CineCalendar.Showtimes;
using CineCalendar.Sync;

namespace CineCalendar.Listings;

/// <summary>Finds cinemas, and records which ones are being looked at so the sync knows what to refresh.</summary>
public sealed class CinemaDirectory(IDbContextFactory<AppDbContext> databases, IOptionsMonitor<ShowtimesOptions> options, SyncSignal signal, TimeProvider time)
{
    /// <summary>Views are recorded at most this often, so browsing doesn't write to the database on every page.</summary>
    private static readonly TimeSpan ViewInterval = TimeSpan.FromHours(1);

    /// <summary>The chosen cinema, or the default. Null only before the cinema list has first arrived.</summary>
    public async Task<Cinema?> FindOrDefaultAsync(int? chosenId, CancellationToken cancellationToken = default)
    {
        var defaultId = options.CurrentValue.DefaultCinemaId;
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var found = await db.Cinemas.AsNoTracking().Where(c => (c.Id == chosenId && !c.Closed) || c.Id == defaultId).ToListAsync(cancellationToken);
        return found.FirstOrDefault(c => c.Id == chosenId && !c.Closed) ?? found.FirstOrDefault(c => c.Id == defaultId);
    }

    /// <summary>
    /// Open cinemas whose name and address contain every word. Punctuation and spacing are ignored, because the API
    /// lists "Weston Supermare" at an address in "Weston-super-Mare".
    /// </summary>
    public async Task<IReadOnlyList<Cinema>> SearchAsync(string? search, CancellationToken cancellationToken = default)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var open = await db.Cinemas.AsNoTracking().Where(c => !c.Closed).ToListAsync(cancellationToken);
        var words = (search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Squash).Where(w => w.Length > 0).ToList();
        return [.. open
            .Where(c => Squash(c.Name + c.Address) is var text && words.All(text.Contains))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Marks a cinema as in use and wakes the sync if it has no listings yet. False if it can't be chosen.</summary>
    public async Task<bool> RecordViewAsync(int cinemaId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var cinema = await db.Cinemas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cinemaId && !c.Closed, cancellationToken);
        if (cinema is null)
        {
            return false;
        }

        if (cinema.LastViewedAt is null || cinema.LastViewedAt < now - ViewInterval)
        {
            await db.Cinemas.Where(c => c.Id == cinemaId).ExecuteUpdateAsync(set => set.SetProperty(c => c.LastViewedAt, now), cancellationToken);
            signal.Wake();
        }

        return true;
    }

    private static string Squash(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
