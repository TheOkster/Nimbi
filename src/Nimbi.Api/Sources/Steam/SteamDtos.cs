namespace Nimbi.Api.Sources.Steam;

public sealed record SteamConnection(
    string SteamId64,
    string PersonaName,
    string? AvatarUrl,
    DateTimeOffset ConnectedAt,
    DateTimeOffset? LastSyncedAt,
    int ImportedGameCount,
    bool LibraryPrivate);

public sealed record SteamConnectionDocument
{
    public string OwnerId { get; init; } = "local";
    public SteamConnection? Steam { get; init; }
}

public sealed record SteamConnectionStatus(
    bool Connected,
    bool ImportConfigured,
    string? PersonaName,
    string? AvatarUrl,
    string? SteamId64,
    DateTimeOffset? ConnectedAt,
    DateTimeOffset? LastSyncedAt,
    int? ImportedGameCount,
    bool LibraryPrivate);

public sealed record SteamSyncResult(
    int Added,
    int Updated,
    int Imported,
    DateTimeOffset SyncedAt,
    bool LibraryPrivate);

public sealed class SteamImportException(string message, string clientCode) : Exception(message)
{
    public string ClientCode { get; } = clientCode;
}
