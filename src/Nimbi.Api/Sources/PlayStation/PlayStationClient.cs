using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using Microsoft.AspNetCore.WebUtilities;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.PlayStation;

public static class PlayStationSignIn
{
    internal const string Auth = "https://ca.account.sony.com/api/authz/v3/oauth";
    internal const string ClientId = "09515159-7237-4370-9b40-3806e67c0891";
    internal const string Redirect = "com.scee.psxandroid.scecompcall://redirect";
    internal const string Scope = "psn:mobile.v2.core psn:clientapp";
    public const string NpssoPage = "https://ca.account.sony.com/api/v1/ssocookie";
    public const string AccountPage = "https://www.playstation.com/";

    public static string AuthorizationUrl(string? state = null) => QueryHelpers.AddQueryString(Auth + "/authorize",
        new Dictionary<string, string?>
        {
            ["access_type"] = "offline", ["client_id"] = ClientId, ["redirect_uri"] = Redirect,
            ["response_type"] = "code", ["scope"] = Scope, ["state"] = state
        });

    internal static string? ReadCode(Uri? redirect)
    {
        if (redirect is not { IsAbsoluteUri: true, Scheme: "com.scee.psxandroid.scecompcall", Host: "redirect" } ||
            redirect.UserInfo.Length != 0 || !redirect.IsDefaultPort || redirect.AbsolutePath is not ("" or "/"))
            return null;

        var query = QueryHelpers.ParseQuery(redirect.Query);
        return query.TryGetValue("code", out var code) && code.Count == 1 &&
            code[0] is { Length: >= 8 and <= 1024 } value && value.All(IsTokenCharacter) ? value : null;
    }

    internal static bool IsTokenCharacter(char value) => char.IsAsciiLetterOrDigit(value) || value is '-' or '_' or '.' or '~';
}

internal sealed partial class PlayStationClient(HttpClient http, ILogger<PlayStationClient> log) : IStoreAccountClient
{
    // The public PlayStation mobile client is used for the user's first-party authorization.
    private const string PublicClientSecret = "ucPjka5tntB2KqsP";
    private const string Mobile = "https://m.np.playstation.com/api/";
    private const string PurchasedUrl = "https://web.np.playstation.com/api/graphql/v1/op";
    private const string PurchasedQuery = "827a423f6a8ddca4107ac01395af2ec0eafd8396fc7fa204aaf9b7ed2eefa168";
    private const int PageLimit = 100;
    private const int MaxOffset = 100_000;

    public string Provider => "playstation";
    public string DisplayName => "PlayStation Network";

    public string ParseCode(string input)
    {
        var token = input.Trim();
        if (token.StartsWith('{'))
        {
            try
            {
                using var document = JsonDocument.Parse(token);
                token = document.RootElement.TryGetProperty("npsso", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()?.Trim() ?? "" : "";
            }
            catch (JsonException) { token = ""; }
        }

        if (token.Length == 64 && token.All(PlayStationSignIn.IsTokenCharacter)) return token;
        if (Uri.TryCreate(token, UriKind.Absolute, out var redirect) && PlayStationSignIn.ReadCode(redirect) is not null)
            return token;
        throw new StoreAccountException("Paste the NPSSO value or JSON from Sony’s signed-in page.", 400);
    }

    public async Task<StoreSession> ExchangeAsync(string input, CancellationToken ct)
    {
        var code = Uri.TryCreate(input, UriKind.Absolute, out var redirect) ? PlayStationSignIn.ReadCode(redirect) : null;
        if (code is null)
        {
            using var authorize = new HttpRequestMessage(HttpMethod.Get, PlayStationSignIn.AuthorizationUrl());
            authorize.Headers.Add("Cookie", "npsso=" + input);
            using var response = await SendAsync(authorize, ct);
            code = PlayStationSignIn.ReadCode(response.Headers.Location);
            if (code is null)
                throw new StoreAccountException("PlayStation did not authorize the session. Sign in to Sony again and use a fresh NPSSO value.", 401);
        }

        var session = await ReadTokenAsync(new()
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = PlayStationSignIn.Redirect
        }, ct);
        var summary = await GetAsync<AccountSummary>(Mobile + "trophy/v1/users/me/trophySummary", session.AccessToken!, ct);
        var account = summary.AccountId.ValueKind switch
        {
            JsonValueKind.String => summary.AccountId.GetString(),
            JsonValueKind.Number => summary.AccountId.GetRawText(),
            _ => null
        };
        if (!ulong.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            throw new StoreAccountException("PlayStation did not identify the authorized account.", 502);

        string? displayName = null;
        try
        {
            var profile = await GetAsync<Profile>(Mobile + "userProfile/v1/internal/users/me/profiles", session.AccessToken!, ct);
            displayName = profile.OnlineId;
        }
        catch (StoreAccountException) { /* Account ID is already confirmed. */ }
        return session with { AccountId = account, DisplayName = displayName };
    }

    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) => ReadTokenAsync(new()
    {
        ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["scope"] = PlayStationSignIn.Scope
    }, ct);

    private async Task<StoreSession> ReadTokenAsync(Dictionary<string, string> fields, CancellationToken ct)
    {
        fields["token_format"] = "jwt";
        using var request = new HttpRequestMessage(HttpMethod.Post, PlayStationSignIn.Auth + "/token")
        {
            Content = new FormUrlEncodedContent(fields)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{PlayStationSignIn.ClientId}:{PublicClientSecret}")));
        var token = await ReadAsync<Token>(request, ct, isToken: true);
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new StoreAccountException("PlayStation did not return an access token.", 502);
        return new(token.AccessToken, token.RefreshToken, null, null);
    }

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct)
    {
        var purchased = await ReadPurchasesAsync(access, ct);
        Dictionary<string, PlayedGame> activity;
        try { activity = await ReadPlayHistoryAsync(access, ct); }
        catch (StoreAccountException error) when (error.Status != 401)
        {
            log.LogWarning("PlayStation play history unavailable during library sync (HTTP {Status})", error.Status);
            activity = new(StringComparer.OrdinalIgnoreCase);
        }

        var titles = new List<ImportedTitle>(purchased.Count + activity.Count);
        var addedAt = DateTimeOffset.UtcNow;
        foreach (var (id, purchase) in purchased)
        {
            activity.Remove(id, out var played);
            titles.Add(ToTitle(id, purchase.Name!, Platform(purchase.Platform, id)!, purchase.Image?.Url, played, addedAt,
                CopyFormat.Digital));
        }
        foreach (var (id, played) in activity)
        {
            var name = NonEmpty(played.LocalizedName) ?? NonEmpty(played.Name);
            if (name is not null && Platform(played.Category, id) is { } platform)
                titles.Add(ToTitle(id, name, platform, played.ImageUrl, played, addedAt, null));
        }
        return titles;
    }

    private async Task<Dictionary<string, PurchasedGame>> ReadPurchasesAsync(string access, CancellationToken ct)
    {
        var games = new Dictionary<string, PurchasedGame>(StringComparer.OrdinalIgnoreCase);
        var extensions = JsonSerializer.Serialize(new { persistedQuery = new { version = 1, sha256Hash = PurchasedQuery } });
        for (var offset = 0; ;)
        {
            var variables = JsonSerializer.Serialize(new
            {
                isActive = true, platform = new[] { "ps4", "ps5" }, size = PageLimit, start = offset,
                sortBy = "ACTIVE_DATE", sortDirection = "desc"
            });
            var url = QueryHelpers.AddQueryString(PurchasedUrl, new Dictionary<string, string?>
            {
                ["operationName"] = "getPurchasedGameList", ["variables"] = variables, ["extensions"] = extensions
            });
            var response = await GetAsync<PurchaseResponse>(url, access, ct, web: true);
            if (response.Errors is { Length: > 0 })
                throw new StoreAccountException("PlayStation rejected the digital-library request. Sony may have changed its library API.", 502);
            var page = response.Data?.PurchasedTitlesRetrieve;
            if (page?.Games is null || page.PageInfo?.IsLast is null)
                throw new StoreAccountException("PlayStation returned an incomplete digital library.", 502);

            foreach (var game in page.Games)
            {
                if (game is { IsActive: not false } && ValidTitleId(game.TitleId) && NonEmpty(game.Name) is not null &&
                    Platform(game.Platform, game.TitleId!) is not null)
                    games.TryAdd(game.TitleId!, game);
            }

            if (page.PageInfo.IsLast == true) return games;
            var next = (long?)page.PageInfo.Offset + page.PageInfo.Size;
            if (page.Games.Length == 0 || next is null || next <= offset || next > MaxOffset)
                throw new StoreAccountException("PlayStation returned an invalid digital-library page offset.", 502);
            offset = (int)next.Value;
        }
    }

    private async Task<Dictionary<string, PlayedGame>> ReadPlayHistoryAsync(string access, CancellationToken ct)
    {
        var games = new Dictionary<string, PlayedGame>(StringComparer.OrdinalIgnoreCase);
        for (int? offset = 0; offset is int current;)
        {
            var url = Mobile + $"gamelist/v2/users/me/titles?categories=ps4_game%2Cps5_native_game&limit=200&offset={current}";
            var page = await GetAsync<PlayPage>(url, access, ct);
            if (page.Titles is null)
                throw new StoreAccountException("PlayStation returned incomplete play history.", 502);
            foreach (var game in page.Titles)
                if (game is not null && ValidTitleId(game.TitleId)) games.TryAdd(game.TitleId!, game);
            offset = NextOffset(current, page.NextOffset, page.TotalItemCount, page.Titles.Length);
        }
        return games;
    }

    private static int? NextOffset(int current, int? next, int? total, int count)
    {
        if (next is null && total is int reported && (long)current + count < reported) next = current + count;
        if (next is int value && (value <= current || value > MaxOffset || count == 0))
            throw new StoreAccountException("PlayStation returned invalid pagination.", 502);
        return next;
    }

    private static ImportedTitle ToTitle(string id, string title, string platform, string? image, PlayedGame? played,
        DateTimeOffset addedAt, CopyFormat? format)
    {
        var playtime = ReadDuration(played?.PlayDuration);
        var thumbnail = ImageUrl(image) ?? ImageUrl(played?.ImageUrl);
        return new(title.Trim(), [], [], [], null, new(null, thumbnail),
            new(platform, format == CopyFormat.Digital ? "playstation-store" : "unknown-storefront",
                format, playtime ?? 0, played?.LastPlayedDateTime, played?.FirstPlayedDateTime ?? addedAt, id,
                null, null, null, HasPlaytime: playtime is not null));
    }

    private static string? Platform(string? value, string id) => value?.ToLowerInvariant() switch
    {
        "ps4" or "ps4_game" => "playstation-4",
        "ps5" or "ps5_native_game" => "playstation-5",
        null or "" when id.StartsWith("CUSA", StringComparison.OrdinalIgnoreCase) => "playstation-4",
        null or "" when id.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) => "playstation-5",
        _ => null
    };

    private static bool ValidTitleId(string? value) => value is { Length: >= 5 and <= 64 } &&
        value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') &&
        (value.StartsWith("CUSA", StringComparison.OrdinalIgnoreCase) || value.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase));

    private static long? ReadDuration(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration)) return null;
        try
        {
            var value = XmlConvert.ToTimeSpan(duration);
            return value >= TimeSpan.Zero ? (long)value.TotalSeconds : null;
        }
        catch (Exception error) when (error is FormatException or OverflowException) { return null; }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? ImageUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0
            ? url.AbsoluteUri : null;

    private async Task<T> GetAsync<T>(string url, string access, CancellationToken ct, bool web = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Headers.AcceptLanguage.ParseAdd("en-US");
        if (web)
        {
            request.Headers.Add("apollo-require-preflight", "true");
            request.Headers.Add("x-apollo-operation-name", "getPurchasedGameList");
        }
        return await ReadAsync<T>(request, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try { return await http.SendAsync(request, ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new StoreAccountException("PlayStation took too long to respond. Try syncing again.", 504); }
        catch (HttpRequestException)
        { throw new StoreAccountException("Nimbi could not reach PlayStation Network.", 502); }
    }

    private async Task<T> ReadAsync<T>(HttpRequestMessage request, CancellationToken ct, bool isToken = false)
    {
        using var response = await SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
            (isToken && response.StatusCode == HttpStatusCode.BadRequest))
            throw new StoreAccountException("PlayStation rejected the session. Reconnect your account in Settings.", 401);
        if (!response.IsSuccessStatusCode)
            throw new StoreAccountException($"PlayStation returned HTTP {(int)response.StatusCode}.", (int)response.StatusCode);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(ct)
                ?? throw new StoreAccountException("PlayStation returned an empty response.", 502);
        }
        catch (JsonException) { throw new StoreAccountException("PlayStation returned unexpected data.", 502); }
    }

    private sealed record Token([property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
    private sealed record AccountSummary(JsonElement AccountId);
    private sealed record Profile(string? OnlineId);
    private sealed record PurchaseResponse(PurchaseData? Data, JsonElement[]? Errors);
    private sealed record PurchaseData(PurchasePage? PurchasedTitlesRetrieve);
    private sealed record PurchasePage(PurchasedGame?[]? Games, PurchasePageInfo? PageInfo);
    private sealed record PurchasePageInfo(bool? IsLast, int? Offset, int? Size);
    private sealed record PurchasedGame(string? TitleId, string? Name, string? Platform, bool? IsActive, Image? Image);
    private sealed record Image(string? Url);
    private sealed record PlayPage(PlayedGame?[]? Titles, int? NextOffset, int? TotalItemCount);
    private sealed record PlayedGame(string? TitleId, string? Name, string? LocalizedName, string? Category, string? ImageUrl,
        string? PlayDuration, DateTimeOffset? FirstPlayedDateTime, DateTimeOffset? LastPlayedDateTime);
}
