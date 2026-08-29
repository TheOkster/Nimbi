using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Steam;

public sealed class SteamConnector(SteamWebApiClient webApi) : ISourceConnector
{
    public string SourceId => "steam";
    public string DisplayName => "Steam";

    public async Task<IReadOnlyList<ImportedTitle>> ImportAsync(
        string externalAccountId,
        CancellationToken cancellationToken)
    {
        var owned = await webApi.GetOwnedGamesAsync(externalAccountId, cancellationToken);
        return MapOwnedGames(owned.Games);
    }

    public IReadOnlyList<ImportedTitle> MapOwnedGames(IReadOnlyList<SteamOwnedGame> games) =>
        games
            .Where(game => game.AppId > 0 && !string.IsNullOrWhiteSpace(game.Name))
            .Select(ToImported)
            .ToList();

    private static ImportedTitle ToImported(SteamOwnedGame game)
    {
        var appId = game.AppId.ToString();
        var addedAt = DateTimeOffset.UtcNow;
        var lastPlayed = game.RtimeLastPlayed is > 0
            ? DateTimeOffset.FromUnixTimeSeconds(game.RtimeLastPlayed.Value)
            : (DateTimeOffset?)null;

        return new ImportedTitle(
            appId,
            game.Name!.Trim(),
            [],
            [],
            [],
            null,
            new Artwork(
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg",
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg"),
            new ImportedCopy(
                "pc",
                "steam",
                CopyFormat.Digital,
                Math.Max(0, (long)game.PlaytimeForever) * 60L,
                lastPlayed,
                addedAt,
                appId,
                null,
                null,
                null));
    }
}
