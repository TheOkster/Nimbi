namespace Nimbi.Api.Libraries;

internal sealed record ProviderSyncState(string State, DateTimeOffset ChangedAt, string? Message = null);

internal sealed class LibraryUpdates
{
    private long _revision;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ProviderSyncState> _providers = new(StringComparer.OrdinalIgnoreCase);

    public long Revision => Interlocked.Read(ref _revision);
    public IReadOnlyDictionary<string, ProviderSyncState> ProviderSyncs => _providers;
    public void SetProviderSync(string provider, string state, string? message = null) =>
        _providers[provider] = new(state, DateTimeOffset.UtcNow, message);
    public void NotifyUpdated() => Interlocked.Increment(ref _revision);
}
