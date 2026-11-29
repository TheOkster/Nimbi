using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Epic;

public static class EpicSignIn
{
    public const string Url = "https://www.epicgames.com/id/login?redirectUrl=https%3A%2F%2Fwww.epicgames.com%2Fid%2Fapi%2Fredirect%3FclientId%3D34a02cf8f4414e29b15921876da36f9a%26responseType%3Dcode";
}

internal sealed record EpicToken(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("account_id")] string? AccountId,
    string? DisplayName);

internal sealed partial class EpicClient(HttpClient http) : IStoreAccountClient
{
    private const string Account = "https://account-public-service-prod03.ol.epicgames.com/account/api/";
    private const string Library = "https://library-service.live.use1a.on.epicgames.com/library/api/public/";
    private const string Catalog = "https://catalog-public-service-prod06.ol.epicgames.com/catalog/api/shared/";
    private const string LauncherAgent = "UELauncher/11.0.1-14907503+++Portal+Release-Live Windows/10.0.19041.1.256.64bit";

    // This is the launcher client used by the existing Epic authorization-code flow.
    private const string LauncherAuthorization = "MzRhMDJjZjhmNDQxNGUyOWIxNTkyMTg3NmRhMzZmOWE6ZGFhZmJjY2M3Mzc3NDUwMzlkZmZlNTNkOTRmYzc2Y2Y=";

    public string Provider => "epic";
    public string DisplayName => "Epic Games";

    public Task<StoreSession> ExchangeAsync(string code, CancellationToken ct) => TokenAsync("authorization_code", "code", code, ct);
    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) => TokenAsync("refresh_token", "refresh_token", refreshToken, ct);

    public string ParseCode(string input)
    {
        var code = input.Trim().Trim('"');
        if (code.StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(code);
                var root = json.RootElement;
                if (root.TryGetProperty("authorizationCode", out var value) || root.TryGetProperty("code", out value))
                    code = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            }
            catch (JsonException) { code = ""; }
        }
        if (code.Length is < 8 or > 256 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new StoreAccountException("Paste the authorization code shown after you sign in to Epic.", 400);
        return code;
    }

    private async Task<StoreSession> TokenAsync(string grant, string field, string value, CancellationToken ct)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = grant,
            [field] = value,
            ["token_type"] = "eg1"
        });
        var token = await ExchangeTokenAsync(form, ct);
        return new(token.AccessToken, token.RefreshToken, token.AccountId, token.DisplayName);
    }

    private async Task<EpicToken> ExchangeTokenAsync(HttpContent form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Account + "oauth/token") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", LauncherAuthorization);
        var token = await SendAsync<EpicToken>(request, "sign-in", ct);
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new StoreAccountException("Epic did not return an access token.", 502);
        return token;
    }

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string accountId, CancellationToken ct)
    {
        var records = new List<Asset>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var query = cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}";
            var page = await GetAsync<LibraryPage>(Library + "items?includeMetadata=true&platform=Windows" + query, access, "library", ct);
            if (page.Records is null) throw new StoreAccountException("Epic returned a library response without game records.", 502);
            records.AddRange(page.Records);
            cursor = page.ResponseMetadata?.NextCursor;
            if (!string.IsNullOrEmpty(cursor) && !cursors.Add(cursor))
                throw new StoreAccountException("Epic repeated a library page. Try syncing again.", 502);
        } while (!string.IsNullOrEmpty(cursor));

        var playtime = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var hasPlaytime = true;
        try
        {
            var times = await GetAsync<Playtime[]>(Library + $"playtime/account/{Uri.EscapeDataString(accountId)}/all",
                access, "playtime", ct);
            foreach (var item in times)
                if (!string.IsNullOrEmpty(item.ArtifactId)) playtime[item.ArtifactId] = Math.Max(0, item.TotalTime);
        }
        catch (StoreAccountException) { hasPlaytime = false; }

        var games = new List<ImportedTitle>();
        var eligible = records.Where(asset => !string.IsNullOrWhiteSpace(asset.Namespace) && asset.Namespace != "ue" &&
            !string.Equals(asset.SandboxType, "PRIVATE", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(asset.AppName) && !string.IsNullOrWhiteSpace(asset.CatalogItemId));
        foreach (var group in eligible.GroupBy(asset => asset.Namespace))
        foreach (var batch in group.DistinctBy(asset => asset.AppName, StringComparer.OrdinalIgnoreCase).Chunk(20))
        {
            var ids = string.Join("&", batch.Select(asset => "id=" + Uri.EscapeDataString(asset.CatalogItemId!)).Distinct());
            var url = Catalog + $"namespace/{Uri.EscapeDataString(group.Key!)}/bulk/items?{ids}&country=US&locale=en-US&includeMainGameDetails=true";
            Dictionary<string, CatalogItem> items;
            try { items = await GetAsync<Dictionary<string, CatalogItem>>(url, access, "catalog", ct); }
            catch (StoreAccountException error) when (error.Status == 404) { continue; }
            foreach (var asset in batch)
            {
                if (!items.TryGetValue(asset.CatalogItemId!, out var item) || !IsGame(item)) continue;
                var providerData = new Dictionary<string, JsonElement>
                {
                    ["epicCatalogItemId"] = JsonSerializer.SerializeToElement(asset.CatalogItemId),
                    ["epicNamespace"] = JsonSerializer.SerializeToElement(asset.Namespace)
                };
                games.Add(new(string.IsNullOrWhiteSpace(item.Title) ? asset.AppName! : item.Title.Trim(),
                    Names(item.Developer), Names(item.Seller?.Name), [], null,
                    new Artwork(Image(item, "DieselGameBoxTall", "OfferImageTall", "Thumbnail"),
                        Image(item, "DieselStoreFrontWide", "OfferImageWide", "Featured")),
                    new("pc", "epic-games-store", CopyFormat.Digital, playtime.GetValueOrDefault(asset.AppName!),
                        null, DateTimeOffset.UtcNow, $"{asset.Namespace}:{asset.AppName}", null, null, null, hasPlaytime,
                        providerData)));
            }
        }
        return games;
    }

    private static string[] Names(string? name) => string.IsNullOrWhiteSpace(name) ? [] : [name.Trim()];

    private static bool IsGame(CatalogItem item)
    {
        var categories = (item.Categories ?? []).Select(category => category.Path).ToHashSet();
        return categories.Contains("applications") &&
            !categories.Overlaps(["digitalextras", "plugins", "plugins/engine"]) &&
            (item.MainGameItem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                categories.Contains("addons/launchable"));
    }

    private static string? Image(CatalogItem item, params string[] types) =>
        types.SelectMany(type => (item.KeyImages ?? []).Where(image => image.Type == type))
            .Select(image => image.Url).FirstOrDefault(url =>
                Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0);

    private async Task<T> GetAsync<T>(string url, string access, string operation, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return await SendAsync<T>(request, operation, ct);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, string operation, CancellationToken ct)
    {
        try
        {
            if (request.Headers.UserAgent.Count == 0)
                request.Headers.TryAddWithoutValidation("User-Agent", LauncherAgent);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new StoreAccountException("Epic is rate limiting requests. Try again shortly.", 429);
            if (response.StatusCode == HttpStatusCode.Unauthorized ||
                (operation == "sign-in" && response.StatusCode == HttpStatusCode.BadRequest))
                throw new StoreAccountException("Epic rejected the code or session. Get a fresh code from Epic and reconnect.", 401);
            if (!response.IsSuccessStatusCode)
                throw new StoreAccountException($"Epic returned HTTP {(int)response.StatusCode} for {operation}.",
                    response.StatusCode == HttpStatusCode.NotFound ? 404 : 502);
            return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException();
        }
        catch (HttpRequestException) { throw new StoreAccountException($"Nimbi could not reach Epic for {operation}.", 502); }
        catch (JsonException) { throw new StoreAccountException($"Epic returned an unreadable {operation} response.", 502); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new StoreAccountException($"Epic took too long to respond for {operation}.", 504);
        }
    }

    private sealed record LibraryPage(Asset[]? Records, PageMetadata? ResponseMetadata);
    private sealed record PageMetadata(string? NextCursor);
    private sealed record Asset(string? AppName, string? CatalogItemId, string? Namespace, string? SandboxType);
    private sealed record Playtime(string? ArtifactId, long TotalTime);
    private sealed record CatalogItem(string? Title, string? Developer, Seller? Seller, Category[]? Categories,
        KeyImage[]? KeyImages, JsonElement MainGameItem);
    private sealed record Seller(string? Name);
    private sealed record Category(string? Path);
    private sealed record KeyImage(string? Type, string? Url);
}
