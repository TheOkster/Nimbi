using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources;

internal sealed class StoreConnectionService<TClient>(TClient client, ProviderCredentials credentials,
    SqliteStoreConnections connections, IGameRepository library, GogActivityQueue gogActivity,
    IgdbAutoEnrichment automatic, IntegrationDiagnostics diagnostics) where TClient : IStoreAccountClient
{
    private readonly SemaphoreSlim _gate = new(1);
    private long _sessionVersion;

    public StoreConnectionStatus Status() => credentials.Status(client.Provider).Saved || client is ITemporaryStoreSession { HasTemporarySession: true }
        ? connections.Read(client.Provider) : new(false, null, null, null);

    public async Task<LibraryImportResult> ConnectAsync(string input, CancellationToken ct)
    {
        var attempt = client is IDiagnosedStoreAccountClient ? diagnostics.Start(client.Provider, "connect") : null;
        attempt?.Record("sign_in_started");
        try
        {
            var code = client.ParseCode(input);
            await _gate.WaitAsync(ct);
            try
            {
                var token = client is IDiagnosedStoreAccountClient diagnosed
                    ? await diagnosed.ExchangeAsync(code, ct, attempt)
                    : await client.ExchangeAsync(code, ct);
                attempt?.Record("session_ready");
                var accountId = token.AccountId;
                if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(token.AccessToken) ||
                    (string.IsNullOrWhiteSpace(token.RefreshToken) && client is not ITemporaryStoreSession { HasTemporarySession: true }))
                    throw new StoreAccountException($"{client.DisplayName} did not return a reusable session.", 502, "session_incomplete");

                credentials.Set(client.Provider, token.RefreshToken is { Length: > 0 } ? new(accountId, token.RefreshToken) : null);
                _sessionVersion++;
                connections.Save(client.Provider, new(true, token.DisplayName, null, null));
                var result = await ImportAsync(token.AccessToken!, accountId, ct, attempt);
                attempt?.Record("completed", read: result.Imported, total: result.Imported, added: result.Added, updated: result.Updated);
                return result;
            }
            finally { _gate.Release(); }
        }
        catch (StoreAccountException error) { attempt?.Record("failed", error.Code ?? "connection_failed", error.ProviderStatus); throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { attempt?.Record("cancelled"); throw; }
        catch (Exception) { attempt?.Record("failed", "unexpected_failure"); throw; }
    }

    public async Task<LibraryImportResult> SyncAsync(CancellationToken ct)
    {
        var attempt = client is IDiagnosedStoreAccountClient ? diagnostics.Start(client.Provider, "sync") : null;
        try
        {
            await _gate.WaitAsync(ct);
            try
            {
                var (access, account) = await RefreshAsync(ct, attempt);
                attempt?.Record("session_ready");
                var result = await ImportAsync(access, account, ct, attempt);
                attempt?.Record("completed", read: result.Imported, total: result.Imported, added: result.Added, updated: result.Updated);
                return result;
            }
            finally { _gate.Release(); }
        }
        catch (StoreAccountException error) { attempt?.Record("failed", error.Code ?? "connection_failed", error.ProviderStatus); throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { attempt?.Record("cancelled"); throw; }
        catch (Exception) { attempt?.Record("failed", "unexpected_failure"); throw; }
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

    private async Task<(string Access, string Account)> RefreshAsync(CancellationToken ct, IntegrationDiagnostics.Attempt? attempt = null)
    {
        var session = credentials.Get(client.Provider);
        if (session is null && client is ITemporaryStoreSession { TemporarySession: { } temporary } &&
            temporary.AccessToken is { Length: > 0 } access && temporary.AccountId is { Length: > 0 } temporaryAccount)
            return (access, temporaryAccount);
        if (session?.ClientId is not { Length: > 0 } account)
            throw new StoreAccountException($"Connect {client.DisplayName} in Settings to sync.", 400, "session_missing");
        var token = client is IDiagnosedStoreAccountClient diagnosed
            ? await diagnosed.RefreshAsync(session.Secret, ct, attempt)
            : await client.RefreshAsync(session.Secret, ct);
        if (!string.IsNullOrEmpty(token.AccountId) && token.AccountId != account)
            throw new StoreAccountException($"{client.DisplayName} returned a session for a different account.", 502, "session_account_mismatch");
        if (!string.IsNullOrWhiteSpace(token.RefreshToken) && token.RefreshToken != session.Secret)
            credentials.Set(client.Provider, new(account, token.RefreshToken));
        return (token.AccessToken!, account);
    }

    private async Task<LibraryImportResult> ImportAsync(string access, string account, CancellationToken ct,
        IntegrationDiagnostics.Attempt? attempt = null)
    {
        attempt?.Record("library_read_started");
        var titles = client is IDiagnosedStoreAccountClient diagnosed
            ? await diagnosed.GetLibraryAsync(access, account, ct, attempt)
            : await client.GetLibraryAsync(access, account, ct);
        attempt?.Record("library_read_completed", read: titles.Count, total: titles.Count);
        ct.ThrowIfCancellationRequested();
        attempt?.Record("import_started", total: titles.Count);
        var merged = await library.MergeImportedAsync(client.Provider, titles, ct);
        attempt?.Record("import_completed", read: merged.Imported, total: merged.Imported, added: merged.Added, updated: merged.Updated);
        connections.Save(client.Provider, connections.Read(client.Provider) with
        { LastSyncedAt = DateTimeOffset.UtcNow, ImportedGameCount = merged.Imported });
        if (client.Provider == "gog") gogActivity.Request();
        if (merged.Imported > 0) automatic.Request();
        return merged;
    }

}
