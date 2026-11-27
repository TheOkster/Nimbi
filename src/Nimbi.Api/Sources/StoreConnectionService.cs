using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources;

internal sealed class StoreConnectionService<TClient>(TClient client, ProviderCredentials credentials,
    SqliteStoreConnections connections, IGameRepository library, GogActivityQueue gogActivity,
    IgdbAutoEnrichment automatic) where TClient : IStoreAccountClient
{
    private readonly SemaphoreSlim _gate = new(1);
    private long _sessionVersion;

    public StoreConnectionStatus Status() => credentials.Status(client.Provider).Saved || client is ITemporaryStoreSession { HasTemporarySession: true }
        ? connections.Read(client.Provider) : new(false, null, null, null);

    public async Task<LibraryImportResult> ConnectAsync(string input, CancellationToken ct)
    {
        var code = client.ParseCode(input);
        await _gate.WaitAsync(ct);
        try
        {
            var token = await client.ExchangeAsync(code, ct);
            var accountId = token.AccountId;
            if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(token.AccessToken) ||
                (string.IsNullOrWhiteSpace(token.RefreshToken) && client is not ITemporaryStoreSession { HasTemporarySession: true }))
                throw new StoreAccountException($"{client.DisplayName} did not return a reusable session.", 502);

            credentials.Set(client.Provider, token.RefreshToken is { Length: > 0 } ? new(accountId, token.RefreshToken) : null);
            _sessionVersion++;
            connections.Save(client.Provider, new(true, token.DisplayName, null, null));
            return await ImportAsync(token.AccessToken!, accountId, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<LibraryImportResult> SyncAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var (access, account) = await RefreshAsync(ct);
            return await ImportAsync(access, account, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            credentials.Set(client.Provider, null);
            if (client is ITemporaryStoreSession temporary) temporary.ClearTemporarySession();
            _sessionVersion++;
            connections.Save(client.Provider, new(false, null, null, null));
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> SyncActivityAsync(Guid gameId, Guid copyId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var game = await library.GetAsync(gameId, ct);
            var copy = game?.Copies.FirstOrDefault(copy => copy.Id == copyId && copy.SourceId == client.Provider);
            if (copy?.ExternalId is not { Length: > 0 } id) return false;
            var (access, account) = await RefreshAsync(ct);
            var activity = await client.GetGameActivityAsync(access, account, id, ct);
            ct.ThrowIfCancellationRequested();
            return library.ApplyStoreActivity(copyId, activity);
        }
        finally { _gate.Release(); }
    }

    public async Task SyncLibraryActivityAsync(Action onUpdated, Action<int> onFailure, CancellationToken ct)
    {
        string access, account;
        long sessionVersion;
        await _gate.WaitAsync(ct);
        try
        {
            if (!Status().Connected) return;
            (access, account) = await RefreshAsync(ct);
            sessionVersion = _sessionVersion;
        }
        finally { _gate.Release(); }

        var games = await library.ListAsync(ct);
        var copies = games.SelectMany(game => game.Copies)
            .Where(copy => copy.SourceId == client.Provider && !string.IsNullOrWhiteSpace(copy.ExternalId)).ToArray();
        if (client is IBatchStoreActivityClient batch)
        {
            IReadOnlyDictionary<string, StoreGameActivity> activities;
            try { activities = await batch.GetLibraryActivityAsync(access, account, copies.Select(copy => copy.ExternalId!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), ct); }
            catch (StoreAccountException error) { onFailure(error.Status); return; }
            foreach (var copy in copies)
            {
                await _gate.WaitAsync(ct);
                try
                {
                    if (sessionVersion != _sessionVersion) return;
                    if (activities.TryGetValue(copy.ExternalId!, out var activity) && library.ApplyStoreActivity(copy.Id, activity)) onUpdated();
                }
                finally { _gate.Release(); }
            }
            return;
        }
        foreach (var copy in copies)
        {
            if (copy.ExternalId is not { Length: > 0 } id) continue;
            await _gate.WaitAsync(ct);
            try
            {
                if (sessionVersion != _sessionVersion) return;
                var activity = await client.GetGameActivityAsync(access, account, id, ct);
                ct.ThrowIfCancellationRequested();
                if (library.ApplyStoreActivity(copy.Id, activity)) onUpdated();
            }
            catch (StoreAccountException error) { if (error.Status != 404) onFailure(error.Status); }
            finally { _gate.Release(); }
        }
    }

    private async Task<(string Access, string Account)> RefreshAsync(CancellationToken ct)
    {
        var session = credentials.Get(client.Provider);
        if (session is null && client is ITemporaryStoreSession { TemporarySession: { } temporary } &&
            temporary.AccessToken is { Length: > 0 } access && temporary.AccountId is { Length: > 0 } temporaryAccount)
            return (access, temporaryAccount);
        if (session?.ClientId is not { Length: > 0 } account)
            throw new StoreAccountException($"Connect {client.DisplayName} in Settings to sync.", 400);
        var token = await client.RefreshAsync(session.Secret, ct);
        if (!string.IsNullOrEmpty(token.AccountId) && token.AccountId != account)
            throw new StoreAccountException($"{client.DisplayName} returned a session for a different account.", 502);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken) && token.RefreshToken != session.Secret)
            credentials.Set(client.Provider, new(account, token.RefreshToken));
        return (token.AccessToken!, account);
    }

    private async Task<LibraryImportResult> ImportAsync(string access, string account, CancellationToken ct)
    {
        var titles = await client.GetLibraryAsync(access, account, ct);
        ct.ThrowIfCancellationRequested();
        var merged = await library.MergeImportedAsync(client.Provider, titles, ct);
        connections.Save(client.Provider, connections.Read(client.Provider) with
        { LastSyncedAt = DateTimeOffset.UtcNow, ImportedGameCount = merged.Imported });
        if (client.Provider == "gog") gogActivity.Request();
        if (merged.Imported > 0) automatic.Request();
        return merged;
    }

}
