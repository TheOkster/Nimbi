using Nimbi.Api.Libraries;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Ea;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.PlayStation;
using Nimbi.Api.Sources.Steam;
using Nimbi.Api.Sources.Ubisoft;

namespace Nimbi.Api.Sources;

internal sealed class StartupSyncWorker(SteamConnectionService steam,
    StoreConnectionService<EpicClient> epic, StoreConnectionService<GogClient> gog,
    StoreConnectionService<EaClient> ea, StoreConnectionService<PlayStationClient> playstation,
    StoreConnectionService<UbisoftClient> ubisoft,
    LibraryUpdates updates, ILogger<StartupSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await Task.WhenAll(SyncSteamAsync(stoppingToken), SyncStoreAsync(epic, "epic", "Epic", true, stoppingToken),
            SyncStoreAsync(gog, "gog", "GOG", false, stoppingToken), SyncStoreAsync(ea, "ea", "EA", true, stoppingToken),
            SyncStoreAsync(playstation, "playstation", "PlayStation", true, stoppingToken),
            SyncStoreAsync(ubisoft, "ubisoft", "Ubisoft", true, stoppingToken));
    }

    private async Task SyncSteamAsync(CancellationToken ct)
    {
        updates.SetProviderSync("steam", "syncing");
        try
        {
            var status = await steam.GetStatusAsync(ct);
            if (!status.Connected) { updates.SetProviderSync("steam", "skipped", "Not connected or not configured"); return; }
            var result = await steam.SyncAsync(ct);
            updates.NotifyUpdated();
            updates.SetProviderSync("steam", "synced", result.LibraryPrivate ? "Library is private" : null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { updates.SetProviderSync("steam", "cancelled"); }
        catch (Exception error) { updates.SetProviderSync("steam", "failed", "Sync failed; see logs"); logger.LogWarning("Steam launch sync failed ({ErrorType}).", error.GetType().Name); }
    }

    private async Task SyncStoreAsync<T>(StoreConnectionService<T> store, string provider, string name, bool activity, CancellationToken ct)
        where T : IStoreAccountClient
    {
        updates.SetProviderSync(provider, "syncing");
        try
        {
            if (!store.Status().Connected) { updates.SetProviderSync(provider, "skipped", "Not connected"); return; }
            await store.SyncAsync(ct);
            updates.NotifyUpdated();
            if (activity)
            {
                var activityFailures = 0;
                await store.SyncLibraryActivityAsync(updates.NotifyUpdated,
                    status => { activityFailures++; logger.LogWarning("{Provider} activity sync failed (status {Status}).", name, status); }, ct);
                updates.SetProviderSync(provider, activityFailures > 0 ? "partial" : "synced",
                    activityFailures > 0 ? $"Some activity lookups failed ({activityFailures})" : null);
            }
            else updates.SetProviderSync(provider, "synced");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { updates.SetProviderSync(provider, "cancelled"); }
        catch (StoreAccountException error)
        {
            updates.SetProviderSync(provider, "needs-attention", error.Message);
            logger.LogWarning("{Provider} launch sync needs attention ({Status}).", name, error.Status);
        }
        catch (Exception error) { updates.SetProviderSync(provider, "failed", "Sync failed; see logs"); logger.LogWarning("{Provider} launch sync failed ({ErrorType}).", name, error.GetType().Name); }
    }
}
