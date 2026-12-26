namespace CineCalendar.Showtimes;

/// <summary>A page of results. JSON names are the snake_case form of these.</summary>
public sealed record ApiPage<T>(ApiMeta Meta, IReadOnlyList<T> Data);

public sealed record ApiMeta(int? PerPage, int? TotalCount, string? NextCursor);

public sealed record ApiCinema(int Id, string Name, string? Address, bool Closed);

public sealed record ApiFilm(int Id, string Title, int? Runtime);

/// <summary><paramref name="StartsAt"/> is the cinema's local time with its UTC offset, so it holds both.</summary>
public sealed record ApiShowtime(
    long Id,
    int CinemaId,
    IReadOnlyList<int> FilmIds,
    DateTimeOffset StartsAt,
    bool? SoldOut,
    string? BookingLink,
    string? Auditorium,
    IReadOnlyList<string>? AudioLanguages,
    IReadOnlyList<string>? SubtitleLanguages);
