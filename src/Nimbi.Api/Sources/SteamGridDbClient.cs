using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources;

internal sealed record ArtworkCandidate(string Url, string PreviewUrl);

internal sealed class SteamGridDbClient(IHttpClientFactory clients, ProviderCredentials credentials)
{
    public async Task<IReadOnlyList<ArtworkCandidate>> FindArtworkAsync(Game game, string slot, CancellationToken cancellationToken)
    {
        var credential = credentials.Get("steamgriddb")
            ?? throw new ArtworkException("Set up SteamGridDB in Settings to use it.", 503);
        using var client = clients.CreateClient("SteamGridDB");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential.Secret);

        var steamIds = IgdbEnricher.SteamIds(game).Distinct().ToArray();
        var match = steamIds.Length == 1
            ? await GetAsync<GridGame>(client, $"games/steam/{steamIds[0]}", cancellationToken)
            : null;
        if (match is null)
        {
            var results = await GetAsync<GridGame[]>(client,
                $"search/autocomplete/{Uri.EscapeDataString(game.Title)}", cancellationToken);
            var title = IgdbEnricher.Normalize(game.Title);
            var exact = (results ?? []).Where(result => IgdbEnricher.Normalize(result.Name) == title)
                .DistinctBy(result => result.Id).ToArray();
            if (exact.Length > 1) return [];
            if (exact.Length == 1) match = exact[0];
            else
            {
                var ranked = (results ?? []).DistinctBy(result => result.Id)
                    .Select(result => (Game: result, Score: IgdbEnricher.ArtworkTitleSimilarity(game.Title, result.Name ?? "")))
                    .Where(result => result.Score >= 0.89)
                    .OrderByDescending(result => result.Score).Take(2).ToArray();
                if (ranked.Length == 0 || (ranked.Length > 1 && ranked[0].Score - ranked[1].Score < 0.07)) return [];
                match = ranked[0].Game;
            }
        }
        if (match.Id <= 0) return [];

        var collection = slot == "cover" ? "grids" : "heroes";
        var assets = await GetAsync<GridAsset[]>(client,
            $"{collection}/game/{match.Id}?types=static&nsfw=false&humor=false&epilepsy=false", cancellationToken);
        return (assets ?? []).Where(asset => !asset.Nsfw && !asset.Humor && asset.Width > 0 && asset.Height > 0
                && (slot == "cover" ? asset.Height > asset.Width : asset.Width > asset.Height)
                && ArtworkUrls.IsAllowed("steamgriddb", asset.Url))
            .DistinctBy(asset => asset.Url).Take(24)
            .Select(asset => new ArtworkCandidate(asset.Url, ArtworkUrls.IsAllowed("steamgriddb", asset.Thumb)
                ? asset.Thumb! : asset.Url)).ToArray();
    }

    private static async Task<T?> GetAsync<T>(HttpClient client, string path, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var response = await client.GetAsync(path, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new ArtworkException("SteamGridDB rejected the API key. Check it in Settings.");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new ArtworkException("SteamGridDB is rate limiting requests. Try again shortly.", 429);
            if (!response.IsSuccessStatusCode)
                throw new ArtworkException("SteamGridDB could not complete the request. Try again shortly.");
            var envelope = await response.Content.ReadFromJsonAsync<GridResponse<T>>(cancellationToken);
            if (envelope?.Success != true)
                throw new ArtworkException("SteamGridDB returned an unexpected response.");
            return envelope.Data;
        }
        catch (HttpRequestException)
        {
            throw new ArtworkException("Nimbi could not reach SteamGridDB. Try again shortly.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ArtworkException("SteamGridDB took too long to respond. Try again shortly.", 504);
        }
        catch (JsonException)
        {
            throw new ArtworkException("SteamGridDB returned an unexpected response.");
        }
    }

    private sealed record GridResponse<T>(bool Success, T? Data);
    private sealed record GridGame(int Id, string? Name);
    private sealed record GridAsset(string Url, string? Thumb, int Width, int Height, bool Nsfw, bool Humor);
}

internal static class ArtworkUrls
{
    public static bool IsAllowed(string provider, string? url)
    {
        if (url is not { Length: > 0 and <= 2048 } ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0)
            return false;
        return provider switch
        {
            "igdb" => uri.Host == "images.igdb.com" &&
                uri.AbsolutePath.StartsWith("/igdb/image/upload/", StringComparison.Ordinal) &&
                uri.AbsolutePath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase),
            "steamgriddb" => uri.Host == "cdn.steamgriddb.com" &&
                Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp",
            _ => false
        };
    }
}
