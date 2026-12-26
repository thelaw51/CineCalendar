using CineCalendar.Data;
using CineCalendar.Services;
using CineCalendar.Showtimes;
using CineCalendar.Sync;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace CineCalendar.Tests;

/// <summary>The real sync, quota log and SQLite database, with a fake API and a clock the test controls.</summary>
internal sealed class SyncHarness : IAsyncDisposable, IDbContextFactory<AppDbContext>
{
    public const int Weston = 92;
    public const int TheO2 = 58;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"cinecalendar-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<AppDbContext> _options;

    private SyncHarness(DateTimeOffset now)
    {
        // Each look at the clock moves it on, so the client's one-second spacing never has to wait.
        Time = new FakeTimeProvider(now) { AutoAdvanceAmount = TimeSpan.FromSeconds(2) };
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path};Pooling=False").AddInterceptors(new SqlitePragmaInterceptor()).Options;
        Restart();
    }

    public FakeTimeProvider Time { get; }
    public FakeShowtimesApi Api { get; } = new();
    public Settings Options { get; } = new();
    public RequestQuota Quota { get; private set; } = null!;
    public SyncRunner Runner { get; private set; } = null!;

    /// <summary>Defaults to 9:30am on Sunday 27 December 2026.</summary>
    public static async Task<SyncHarness> CreateAsync(DateTimeOffset? now = null)
    {
        var harness = new SyncHarness(now ?? new DateTimeOffset(2026, 12, 27, 9, 30, 0, TimeSpan.Zero));
        await using var db = harness.CreateDbContext();
        await db.Database.MigrateAsync();
        return harness;
    }

    /// <summary>New services over the same database, as after a container restart.</summary>
    public void Restart()
    {
        Quota = new RequestQuota(this, Time);
        var http = new HttpClient(Api, disposeHandler: false) { BaseAddress = new Uri("https://api.example.com/v5/") };
        Runner = new SyncRunner(this, new ShowtimesClient(http, Quota, Options, Time), Quota, new UkClock(Time), Options, NullLogger<SyncRunner>.Instance);
    }

    public Task RunAsync() => Runner.RunDueAsync(TestContext.Current.CancellationToken);

    public AppDbContext CreateDbContext() => new(_options);

    public async Task<Cinema> CinemaAsync(int id)
    {
        await using var db = CreateDbContext();
        return await db.Cinemas.SingleAsync(c => c.Id == id);
    }

    public async Task<List<Showing>> ShowingsAsync()
    {
        await using var db = CreateDbContext();
        return await db.Showings.OrderBy(s => s.Id).ToListAsync();
    }

    public async Task UpdateCinemaAsync(int id, Action<Cinema> change)
    {
        await using var db = CreateDbContext();
        change(await db.Cinemas.SingleAsync(c => c.Id == id));
        await db.SaveChangesAsync();
    }

    public Task ViewAsync(int id) => UpdateCinemaAsync(id, c => c.LastViewedAt = Time.GetUtcNow().UtcDateTime);

    /// <summary>Adds past requests to the log.</summary>
    public async Task SpendAsync(int count, int? cinemaId = null, TimeSpan? ago = null)
    {
        await using var db = CreateDbContext();
        var at = Time.GetUtcNow().UtcDateTime - (ago ?? TimeSpan.FromHours(1));
        db.ApiRequests.AddRange(Enumerable.Range(0, count).Select(_ => new ApiRequest { SentAt = at, Endpoint = "test", CinemaId = cinemaId, StatusCode = 200 }));
        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync()
    {
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            File.Delete(file);
        }

        Api.Dispose();
        return ValueTask.CompletedTask;
    }

    internal sealed class Settings : IOptionsMonitor<ShowtimesOptions>
    {
        public ShowtimesOptions CurrentValue { get; } = new() { ApiToken = "test-token" };
        public ShowtimesOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<ShowtimesOptions, string?> listener) => null;
    }
}
