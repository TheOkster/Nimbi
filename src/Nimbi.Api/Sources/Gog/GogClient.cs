using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Gog;

public static class GogSignIn
{
    internal const string ClientId = "46899977096215655";
    internal const string RedirectUri = "https://embed.gog.com/on_login_success?origin=client";
    public const string Url = "https://auth.gog.com/auth?client_id=" + ClientId +
        "&redirect_uri=https%3A%2F%2Fembed.gog.com%2Fon_login_success%3Forigin%3Dclient&response_type=code&layout=client2";
}

internal sealed class GogClient(HttpClient http) : IStoreAccountClient
{
    // The Galaxy desktop client identifier used by the public login page.
    private const string ClientSecret = "9d85c43b1482497dbbce61f6e4aa173a433796eeae2ca8c5f6129f2dc4de46d9";
    private const string Embedded = "https://embed.gog.com/";
    private const string Gameplay = "https://gameplay.gog.com/";

    public string Provider => "gog";
    public string DisplayName => "GOG";

    public string ParseCode(string input)
    {
        var code = input.Trim();
        if (Uri.TryCreate(code, UriKind.Absolute, out var url) && url.Scheme == "https" &&
            url.Host == "embed.gog.com" && url.IsDefaultPort && url.UserInfo.Length == 0 &&
            url.AbsolutePath == "/on_login_success")
            code = QueryHelpers.ParseQuery(url.Query).TryGetValue("code", out var value) && value.Count == 1
                ? value.ToString() : "";
        if (code.Length is < 8 or > 512 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new StoreAccountException("Paste the GOG sign-in completion URL or its authorization code.", 400);
        return code;
    }

    public async Task<StoreSession> ExchangeAsync(string code, CancellationToken ct)
    {
        var token = await TokenAsync(new Dictionary<string, string?>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = GogSignIn.RedirectUri
        }, ct);
        var session = ToSession(token);
        if (session.AccountId is null || session.RefreshToken is null) return session;
        try
        {
            var user = await GetAsync<User>(Embedded + "userData.json", session.AccessToken, ct);
            return session with { DisplayName = user.Username };
        }
        catch (StoreAccountException) { return session; }
    }

    public async Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) =>
        ToSession(await TokenAsync(new Dictionary<string, string?>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        }, ct));

    private static StoreSession ToSession(Token token)
    {
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new StoreAccountException("GOG did not return an access token.", 502);
        return new(token.AccessToken, token.RefreshToken, token.UserId, null);
    }

    private Task<Token> TokenAsync(Dictionary<string, string?> query, CancellationToken ct)
    {
        query["client_id"] = GogSignIn.ClientId;
        query["client_secret"] = ClientSecret;
        return GetAsync<Token>(QueryHelpers.AddQueryString("https://auth.gog.com/token", query), null, ct);
    }

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct)
    {
        var games = new Dictionary<long, ImportedTitle>();
        int totalPages;
        for (var page = 1; ; page++)
        {
            var result = await GetAsync<ProductPage>($"{Embedded}account/getFilteredProducts?mediaType=1&page={page}", access, ct);
            if (result.TotalPages is not (>= 0 and <= 1000) || result.Products is null)
                throw new StoreAccountException("GOG returned an incomplete owned library.", 502);
            totalPages = result.TotalPages.Value;
            foreach (var item in result.Products)
            {
                if (item.Id <= 0 || item.IsDlc == true || string.IsNullOrWhiteSpace(item.Title)) continue;
                var thumbnail = ImageUrl(item.Image);
                games.TryAdd(item.Id, new(item.Title.Trim(), [], [], [], null,
                    new Artwork(ImageUrl(item.CoverVertical) ?? thumbnail, thumbnail),
                    new("pc", "gog", CopyFormat.Digital, 0, null, DateTimeOffset.UtcNow,
                        item.Id.ToString(CultureInfo.InvariantCulture), null, null, null, HasPlaytime: false)));
            }
            if (page >= totalPages) return games.Values.ToArray();
        }
    }

    public async Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct)
    {
        if (!long.TryParse(externalId, NumberStyles.None, CultureInfo.InvariantCulture, out var product) || product <= 0)
            throw new StoreAccountException("This copy has no valid GOG product ID.", 400);
        var user = Uri.EscapeDataString(account);
        var productId = product.ToString(CultureInfo.InvariantCulture);
        IReadOnlyList<Achievement>? achievements = null;
        StoreAccountException? achievementError = null;
        StoreAccountException? playtimeError = null;
        try { achievements = await ReadAchievementsAsync(access, productId, user, ct); }
        catch (StoreAccountException error) { achievementError = error; }
        long? seconds = null;
        try
        {
            var playtime = await GetAsync<Sessions>($"{Gameplay}games/{productId}/users/{user}/sessions", access, ct);
            if (playtime.TimeSum is >= 0 and <= long.MaxValue / 60) seconds = playtime.TimeSum * 60;
        }
        catch (StoreAccountException error) { if (error.Status != 404) playtimeError = error; }
        if (achievements is null && seconds is null)
            throw achievementError ?? playtimeError
                ?? new StoreAccountException("GOG has no achievement or playtime data for this game.", 404);
        return new(achievements, seconds);
    }

    private async Task<IReadOnlyList<Achievement>?> ReadAchievementsAsync(string access, string product,
        string user, CancellationToken ct)
    {
        var url = $"{Gameplay}clients/{product}/users/{user}/achievements";
        var result = new List<Achievement>();
        var seen = new HashSet<string>();
        string? cursor = null;
        do
        {
            AchievementPage page;
            try
            {
                page = await GetAsync<AchievementPage>(cursor is null ? url : QueryHelpers.AddQueryString(url, "page_token", cursor), access, ct);
            }
            catch (StoreAccountException error) when (error.Status == 404 && cursor is null) { return null; }
            if (page.Items is null)
                throw new StoreAccountException("GOG returned incomplete achievement data.", 502);
            foreach (var item in page.Items)
            {
                var id = item.Key ?? item.Id;
                if (string.IsNullOrWhiteSpace(id)) continue;
                var unlocked = !string.IsNullOrWhiteSpace(item.UnlockedOn);
                var date = DateTimeOffset.TryParse(item.UnlockedOn, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
                    ? when : (DateTimeOffset?)null;
                result.Add(new(id, item.Name ?? id, item.Description ?? "", unlocked, unlocked ? 100 : 0, date, item.Visible == false));
            }
            cursor = page.NextPageToken;
            if (!string.IsNullOrEmpty(cursor) && !seen.Add(cursor))
                throw new StoreAccountException("GOG repeated an achievements page.", 502);
        } while (!string.IsNullOrEmpty(cursor));
        return result.Count == 0 ? null : result.DistinctBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }

    private static string? ImageUrl(string? value)
    {
        if (value?.StartsWith("//", StringComparison.Ordinal) == true) value = "https:" + value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0
            ? uri.AbsoluteUri : null;
    }

    private async Task<T> GetAsync<T>(string url, string? access, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (access is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            request.Headers.Add("X-Gog-Lc", "en-US");
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized ||
                (access is null && response.StatusCode == HttpStatusCode.BadRequest))
                throw new StoreAccountException("GOG rejected the code or session. Sign in again to get a new code.", 401);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new StoreAccountException("GOG is rate limiting requests. Try again shortly.", 429);
            if (!response.IsSuccessStatusCode)
                throw new StoreAccountException($"GOG returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode == HttpStatusCode.NotFound ? 404 : 502);
            return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException();
        }
        catch (HttpRequestException) { throw new StoreAccountException("Nimbi could not reach GOG.", 502); }
        catch (JsonException) { throw new StoreAccountException("GOG returned unreadable data.", 502); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new StoreAccountException("GOG took too long to respond.", 504);
        }
    }

    private sealed record Token(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("user_id")] string? UserId);
    private sealed record User(string? Username);
    private sealed record ProductPage(int? TotalPages, Product[]? Products);
    private sealed record Product(long Id, string? Title, string? Image, string? CoverVertical, bool? IsDlc);
    private sealed record Sessions([property: JsonPropertyName("time_sum")] long? TimeSum);
    private sealed record AchievementPage(GogAchievement[]? Items,
        [property: JsonPropertyName("next_page_token")] string? NextPageToken);
    private sealed record GogAchievement(
        [property: JsonPropertyName("achievement_id")] string? Id,
        [property: JsonPropertyName("achievement_key")] string? Key,
        string? Name, string? Description, bool? Visible,
        [property: JsonPropertyName("date_unlocked")] string? UnlockedOn);
}
