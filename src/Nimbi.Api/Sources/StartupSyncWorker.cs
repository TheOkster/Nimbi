using Nimbi.Api.Libraries;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.Steam;

namespace Nimbi.Api.Sources;

internal sealed class StartupSyncWorker(GogActivityQueue gogActivity, SteamConnectionService steam,
    StoreConnectionService<EpicClient> epic, LibraryUpdates updates, ILogger<StartupSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        gogActivity.Request();
        await SyncSteamAsync(stoppingToken);
        if (!stoppingToken.IsCancellationRequested)
            await SyncEpicAsync(stoppingToken);
    }

    private async Task SyncSteamAsync(CancellationToken ct)
    {
        try
        {
            if (!(await steam.GetStatusAsync(ct)).Connected) return;
            await steam.SyncAsync(ct);
            updates.NotifyUpdated();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) { logger.LogWarning("Steam launch sync failed ({ErrorType}).", error.GetType().Name); }
    }

    private async Task SyncEpicAsync(CancellationToken ct)
    {
        try
        {
            if (!epic.Status().Connected) return;
            await epic.SyncAsync(ct);
            updates.NotifyUpdated();
            await epic.SyncLibraryActivityAsync(updates.NotifyUpdated,
                status => logger.LogWarning("Epic activity sync failed (status {Status}).", status), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) { logger.LogWarning("Epic launch sync failed ({ErrorType}).", error.GetType().Name); }
    }
}
