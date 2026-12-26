namespace CineCalendar.Sync;

/// <summary>Lets a page wake the sync, so a newly picked cinema is fetched without waiting for the next check.</summary>
public sealed class SyncSignal : IDisposable
{
    private readonly SemaphoreSlim _wake = new(0, 1);

    public void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already awake.
        }
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _wake.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _wake.Dispose();
}

/// <summary>Checks for due syncs every minute and whenever it's woken. A check that finds nothing due costs no requests.</summary>
public sealed partial class SyncService(SyncRunner runner, SyncSignal signal, ILogger<SyncService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await runner.RunDueAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Anything unexpected must not stop the loop for good. The claimed attempt time stops it repeating at once.
                LogUnexpected(e);
            }

            await signal.WaitAsync(Interval, stoppingToken);
        }
    }

    [LoggerMessage(LogLevel.Error, "The sync hit an unexpected error")]
    private partial void LogUnexpected(Exception exception);
}
