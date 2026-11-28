using Nimbi.Api.Models;

namespace Nimbi.Api.Sources;

internal sealed record StoreSession(string? AccessToken, string? RefreshToken, string? AccountId, string? DisplayName);
public sealed record StoreGameActivity(IReadOnlyList<Achievement>? Achievements, long? PlaytimeSeconds = null);
internal sealed class StoreAccountException(string message, int status, string? code = null, int? providerStatus = null) : Exception(message)
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
    public int? ProviderStatus { get; } = providerStatus;
}

internal interface IStoreAccountClient
{
    string Provider { get; }
    string DisplayName { get; }
    string ParseCode(string input);
    Task<StoreSession> ExchangeAsync(string code, CancellationToken ct);
    Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct);
    Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct);
    Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct);
}

internal interface IBatchStoreActivityClient
{
    Task<IReadOnlyDictionary<string, StoreGameActivity>> GetLibraryActivityAsync(
        string access, string account, IReadOnlyList<string> externalIds, CancellationToken ct);
}

internal interface IDiagnosedStoreAccountClient : IStoreAccountClient
{
    Task<StoreSession> ExchangeAsync(string code, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt);
    Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt);
    Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct,
        IntegrationDiagnostics.Attempt? attempt);
}

internal interface ITemporaryStoreSession
{
    bool HasTemporarySession { get; }
    StoreSession? TemporarySession { get; }
    void ClearTemporarySession();
}
