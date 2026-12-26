using Microsoft.EntityFrameworkCore;

using CineCalendar.Data;

namespace CineCalendar.Listings;

/// <summary>One film on one day, with its showings in time order. A double bill counts as one.</summary>
public sealed record FilmDay(string Title, int? RuntimeMinutes, IReadOnlyList<Showing> Showings);

/// <summary>Reads stored listings for the pages. Never calls the API.</summary>
public sealed class ListingsQuery(IDbContextFactory<AppDbContext> databases)
{
    /// <summary>"After 6pm" includes a 6:00pm start.</summary>
    public static readonly TimeOnly Evening = new(18, 0);

    /// <summary>How many different films are on each day of a month. Days with none are left out.</summary>
    public async Task<IReadOnlyDictionary<DateOnly, int>> CountFilmsAsync(int cinemaId, DateOnly month, bool eveningOnly, CancellationToken cancellationToken = default)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var next = first.AddMonths(1);
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var showings = await Filter(db, cinemaId, eveningOnly)
            .Where(s => s.LocalDate >= first && s.LocalDate < next)
            .Select(s => new { s.LocalDate, s.FilmIds })
            .ToListAsync(cancellationToken);
        return showings.GroupBy(s => s.LocalDate).ToDictionary(g => g.Key, g => g.Select(s => BillingKey(s.FilmIds)).Distinct().Count());
    }

    /// <summary>The films on one day, ordered by first showing.</summary>
    public async Task<IReadOnlyList<FilmDay>> GetDayAsync(int cinemaId, DateOnly day, bool eveningOnly, CancellationToken cancellationToken = default)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var showings = await Filter(db, cinemaId, eveningOnly).Where(s => s.LocalDate == day).ToListAsync(cancellationToken);
        var ids = showings.SelectMany(s => s.FilmIds).Distinct().ToList();
        var films = await db.Films.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, cancellationToken);

        return [.. showings
            .GroupBy(s => BillingKey(s.FilmIds))
            .Select(g => ToFilmDay(g.First().FilmIds, [.. g.OrderBy(s => s.StartsAt).ThenBy(s => s.Auditorium, StringComparer.Ordinal)], films))
            .OrderBy(f => f.Showings[0].StartsAt)
            .ThenBy(f => f.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The last day with any showing, which is as far as "next month" needs to go.</summary>
    public async Task<DateOnly?> GetLastDayAsync(int cinemaId, CancellationToken cancellationToken = default)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        return await db.Showings.Where(s => s.CinemaId == cinemaId).MaxAsync(s => (DateOnly?)s.LocalDate, cancellationToken);
    }

    private static IQueryable<Showing> Filter(AppDbContext db, int cinemaId, bool eveningOnly)
    {
        var showings = db.Showings.AsNoTracking().Where(s => s.CinemaId == cinemaId);
        return eveningOnly ? showings.Where(s => s.LocalTime >= Evening) : showings;
    }

    private static string BillingKey(List<int> filmIds) => string.Join(',', filmIds);

    private static FilmDay ToFilmDay(List<int> filmIds, IReadOnlyList<Showing> showings, Dictionary<int, Film> films)
    {
        var known = filmIds.Where(films.ContainsKey).Select(id => films[id]).ToList();
        var title = known.Count == 0 ? "Title not available" : string.Join(" + ", known.Select(f => f.Title));

        // A total that leaves out one film's length would be wrong, so show none.
        int? runtime = known.Count > 0 && known.Count == filmIds.Count && known.All(f => f.RuntimeMinutes is not null)
            ? known.Sum(f => f.RuntimeMinutes)
            : null;
        return new FilmDay(title, runtime, showings);
    }
}
