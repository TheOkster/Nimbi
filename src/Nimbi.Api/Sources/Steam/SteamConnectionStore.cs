namespace Nimbi.Api.Sources.Steam;

public interface ISteamConnectionStore
{
    Task<SteamConnectionDocument> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(SteamConnectionDocument document, CancellationToken cancellationToken);
}
