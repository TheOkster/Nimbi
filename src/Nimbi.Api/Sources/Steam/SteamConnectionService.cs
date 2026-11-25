using Microsoft.Extensions.Options;
using Nimbi.Api.Libraries;

namespace Nimbi.Api.Sources.Steam;

public sealed class SteamConnectionService(
    SteamOpenIdClient openId,
    SteamCommunityClient community,
    SteamWebApiClient webApi,
    SteamConnector connector,
    ISteamConnectionStore connections,
    IGameRepository library,
    IOptions<SteamOptions> options)
{
    private static readonly TimeSpan MinSyncInterval = TimeSpan.FromSeconds(45);
    private readonly object _gate = new();
    private DateTimeOffset _lastSyncAttempt = DateTimeOffset.MinValue;

    public string CreateConnectUrl() => openId.CreateLoginUrl();

    public async Task<SteamConnectionStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var document = await connections.LoadAsync(cancellationToken);
        return ToStatus(document.Steam);
    }

    public async Task<string> CompleteConnectAsync(IQueryCollection query, CancellationToken cancellationToken)
    {
        try
        {
            var steamId = await openId.VerifyAsync(query, cancellationToken);
            var profile = await community.GetProfileAsync(steamId, cancellationToken);
            var existing = await connections.LoadAsync(cancellationToken);
            var connection = new SteamConnection(
                steamId,
                profile.PersonaName,
                profile.AvatarUrl,
                DateTimeOffset.UtcNow,
                existing.Steam?.LastSyncedAt,
                existing.Steam?.ImportedGameCount ?? 0,
                existing.Steam?.LibraryPrivate ?? false);

            await connections.SaveAsync(existing with { Steam = connection }, cancellationToken);

            var synced = await SyncAsync(cancellationToken);
            return ClientRedirect(synced.LibraryPrivate ? "private" : "connected");
        }
        catch (SteamImportException ex)
        {
            return ClientRedirect(ex.ClientCode);
        }
        catch (Exception)
        {
            return ClientRedirect("failed");
        }
    }

    public async Task<SteamSyncResult> SyncAsync(CancellationToken cancellationToken)
    {
        if (!webApi.IsConfigured)
        {
            throw new SteamImportException("Steam import is not configured on this server.", "unconfigured");
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _lastSyncAttempt < MinSyncInterval)
            {
                throw new SteamImportException("Steam was just synced. Try again in a minute.", "rate_limited");
            }

            _lastSyncAttempt = now;
        }

        var document = await connections.LoadAsync(cancellationToken);
        if (document.Steam is null)
        {
            throw new SteamImportException("Connect Steam before syncing.", "denied");
        }

        var owned = await webApi.GetOwnedGamesAsync(document.Steam.SteamId64, cancellationToken);
        if (!owned.GameListVisible)
        {
            var hidden = document.Steam with
            {
                LastSyncedAt = DateTimeOffset.UtcNow,
                LibraryPrivate = true
            };
            await connections.SaveAsync(document with { Steam = hidden }, cancellationToken);
            return new SteamSyncResult(0, 0, hidden.ImportedGameCount, hidden.LastSyncedAt!.Value, true);
        }

        var titles = connector.MapOwnedGames(owned.Games);
        var merged = await library.MergeImportedAsync(connector.SourceId, titles, cancellationToken);

        var updated = document.Steam with
        {
            LastSyncedAt = DateTimeOffset.UtcNow,
            ImportedGameCount = merged.Imported,
            LibraryPrivate = false
        };
        await connections.SaveAsync(document with { Steam = updated }, cancellationToken);

        return new SteamSyncResult(
            merged.Added,
            merged.Updated,
            merged.Imported,
            updated.LastSyncedAt!.Value,
            false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        var document = await connections.LoadAsync(cancellationToken);
        await connections.SaveAsync(document with { Steam = null }, cancellationToken);
    }

    private SteamConnectionStatus ToStatus(SteamConnection? steam) => steam is null
        ? new SteamConnectionStatus(false, webApi.IsConfigured, null, null, null, null, null, null, false)
        : new SteamConnectionStatus(
            true,
            webApi.IsConfigured,
            steam.PersonaName,
            steam.AvatarUrl,
            steam.SteamId64,
            steam.ConnectedAt,
            steam.LastSyncedAt,
            steam.ImportedGameCount,
            steam.LibraryPrivate);

    private string ClientRedirect(string code)
        => $"{options.Value.ClientOrigin.TrimEnd('/')}/?steam={Uri.EscapeDataString(code)}"
            + (options.Value.DesktopClient ? "&desktop=photino" : "");
}
