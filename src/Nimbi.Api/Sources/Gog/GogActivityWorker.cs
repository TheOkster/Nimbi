using System.Threading.Channels;
using Nimbi.Api.Libraries;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Steam;

namespace Nimbi.Api.Sources.Gog;

internal sealed class GogActivityQueue
{
    private readonly Channel<bool> _requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private int _syncing;

    public ChannelReader<bool> Requests => _requests.Reader;
    public bool IsSyncing => Volatile.Read(ref _syncing) == 1;
    public void Request() => _requests.Writer.TryWrite(true);
    public void SetSyncing(bool syncing) => Volatile.Write(ref _syncing, syncing ? 1 : 0);
}

internal sealed class GogActivityWorker(GogActivityQueue queue, StoreConnectionService<GogClient> store,
    StoreConnectionService<EpicClient> epic, SteamConnectionService steam,
    LibraryUpdates updates, ILogger<GogActivityWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not run credential lookups or remote requests on the host's startup path.
        await Task.Yield();
        try { await ProcessRequestsAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ProcessRequestsAsync(CancellationToken stoppingToken)
    {
        await foreach (var _ in queue.Requests.ReadAllAsync(stoppingToken))
        {
            var failures = new Dictionary<int, int>();
            queue.SetSyncing(true);
            try
            {
                await store.SyncLibraryActivityAsync(updates.NotifyUpdated,
                    status => failures[status] = failures.GetValueOrDefault(status) + 1, stoppingToken);
            }
            catch (StoreAccountException error)
            {
                logger.LogWarning("GOG activity sync could not start (status {Status}).", error.Status);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogError("GOG activity sync stopped unexpectedly ({ErrorType}).", error.GetType().Name);
            }
            finally
            {
                queue.SetSyncing(false);
                foreach (var (status, count) in failures)
                    logger.LogWarning("GOG activity was unavailable for {Count} game(s) (status {Status}).", count, status);
            }
            try
            {
                if ((await steam.GetStatusAsync(stoppingToken)).Connected)
                {
                    await steam.SyncAsync(stoppingToken);
                    updates.NotifyUpdated();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning("Steam launch sync failed ({ErrorType}).", error.GetType().Name); }
            try
            {
                if (epic.Status().Connected)
                {
                    await epic.SyncAsync(stoppingToken);
                    updates.NotifyUpdated();
                    await epic.SyncLibraryActivityAsync(updates.NotifyUpdated,
                        status => logger.LogWarning("Epic activity sync failed (status {Status}).", status), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogWarning("Epic launch sync failed ({ErrorType}).", error.GetType().Name); }
        }
    }
}
