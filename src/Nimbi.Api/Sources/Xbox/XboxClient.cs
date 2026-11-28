using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Xbox;

public static class XboxSignIn
{
    internal const string ClientId = "38cd2fa8-66fd-4760-afb2-405eb65d5b0c";
    internal const string Redirect = "https://login.live.com/oauth20_desktop.srf";
    internal const string Scope = "Xboxlive.signin Xboxlive.offline_access";
    public const string Url = "https://login.live.com/oauth20_authorize.srf?client_id=" + ClientId +
        "&response_type=code&approval_prompt=auto&scope=Xboxlive.signin%20Xboxlive.offline_access&redirect_uri=" + Redirect;
    internal const string TokenUrl = "https://login.live.com/oauth20_token.srf";
}

internal sealed class XboxClient(HttpClient http) : IDiagnosedStoreAccountClient
{
    // Xbox Live expects PascalCase in the authentication payload, unlike the web JSON defaults.
    private static readonly JsonSerializerOptions AuthJson = new();
    private static readonly (string Device, string Platform)[] DevicePlatforms =
        [("XboxSeries", "xbox-series"), ("XboxOne", "xbox-one"), ("Xbox360", "xbox-360"), ("PC", "pc"), ("Win32", "pc")];
    public string Provider => "xbox";
    public string DisplayName => "Xbox";

    public string ParseCode(string input)
    {
        var value = input.Trim().Trim('"');
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            var query = QueryHelpers.ParseQuery(uri.Query);
            value = uri.Scheme == "https" && uri.Host == "login.live.com" && uri.IsDefaultPort &&
                uri.UserInfo.Length == 0 && uri.AbsolutePath == "/oauth20_desktop.srf" &&
                query.TryGetValue("code", out var codes) && codes.Count == 1 ? codes[0] ?? "" : "";
        }
        if (value.Length is >= 8 and <= 2048 && !value.Any(char.IsWhiteSpace)) return value;
        throw new StoreAccountException("Paste the Microsoft sign-in code or complete callback URL.", 400, "callback_invalid");
    }

    public Task<StoreSession> ExchangeAsync(string code, CancellationToken ct) => ExchangeAsync(code, ct, null);

    public Task<StoreSession> ExchangeAsync(string code, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt) =>
        RequestTokenAsync("authorization_code", "code", code, attempt, ct);

    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) => RefreshAsync(refreshToken, ct, null);

    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt) =>
        RequestTokenAsync("refresh_token", "refresh_token", refreshToken, attempt, ct);

    private async Task<StoreSession> RequestTokenAsync(string grant, string field, string value,
        IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, XboxSignIn.TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = grant, [field] = value, ["scope"] = XboxSignIn.Scope,
                ["client_id"] = XboxSignIn.ClientId, ["redirect_uri"] = XboxSignIn.Redirect
            })
        };
        var token = await ReadResponseAsync(request, grant == "refresh_token" ? "microsoft_token_refresh" : "microsoft_token_exchange",
            "Microsoft sign-in", attempt, ct);
        if (ReadString(token, "access_token") is not { Length: > 0 } access)
            throw new StoreAccountException("Microsoft did not return an access token.", 502, "microsoft_access_token_missing");
        var profile = await AuthorizeAsync(access, attempt, ct);
        return new(profile.Header, ReadString(token, "refresh_token"), profile.Xuid, profile.Gamertag);
    }

    public Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct) =>
        GetLibraryAsync(access, account, ct, null);

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct,
        IntegrationDiagnostics.Attempt? attempt)
    {
        var url = $"https://titlehub.xboxlive.com/users/xuid({Uri.EscapeDataString(account)})/titles/titlehistory/decoration/detail,image,achievement,scid,productId?maxItems=1000";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Authorization", access);
        request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "2");
        request.Headers.TryAddWithoutValidation("x-xbl-client-name", "XboxApp");
        request.Headers.TryAddWithoutValidation("x-xbl-client-type", "UWA");
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US"));
        var history = await ReadResponseAsync(request, "title_history", "Xbox play history", attempt, ct);
        if (!TryArray(history, "titles", out var titles))
            throw new StoreAccountException("Xbox returned incomplete title history.", 502, "title_history_missing");
        var ids = titles.EnumerateArray().Select(title => ReadString(title, "titleId"))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var playtime = await ReadPlaytimeAsync(access, account, ids, attempt, ct);
        var result = new List<ImportedTitle>();
        foreach (var title in titles.EnumerateArray())
        {
            if (!TryString(title, "titleId", out var id) || !TryString(title, "name", out var name)) continue;
            var devices = ReadStrings(title, "devices");
            var platforms = DevicePlatforms.Where(entry => devices.Contains(entry.Device, StringComparer.OrdinalIgnoreCase))
                .Select(entry => entry.Platform).Distinct(StringComparer.Ordinal).ToArray();
            var cover = ReadImage(title, "BoxArt") ?? ReadString(title, "displayImage");
            var hero = ReadImage(title, "SuperHeroArt") ?? cover;
            var detail = title.TryGetProperty("detail", out var d) ? d : default;
            var developers = ReadDetail(detail, "developerName");
            var publishers = ReadDetail(detail, "publisherName");
            DateOnly? release = DateOnly.TryParse(ReadDetail(detail, "releaseDate").FirstOrDefault(), out var date) ? date : null;
            var hasPlaytime = playtime.TryGetValue(id, out var seconds);
            var productId = ReadString(title, "productId");
            var providerData = new Dictionary<string, JsonElement>
            {
                [GameCopy.SupportedPlatformIdsKey] = JsonSerializer.SerializeToElement(platforms)
            };
            if (productId is not null) providerData["xboxProductId"] = JsonSerializer.SerializeToElement(productId);
            var copy = new ImportedCopy(platforms.Length == 1 ? platforms[0] : "xbox", "microsoft-store", null, seconds, null, DateTimeOffset.UtcNow, id,
                null, null, null, HasPlaytime: hasPlaytime,
                ProviderData: providerData);
            result.Add(new(name.Trim(), developers, publishers, ReadDetail(detail, "genres"), release,
                new(cover, hero), copy));
        }
        if (result.Count == 0 && titles.GetArrayLength() != 0)
            throw new StoreAccountException("Xbox title history could not be parsed.", 502, "title_history_unreadable");
        attempt?.Record("title_history_parsed", result.Count == 0 ? "empty" : null, read: result.Count, total: titles.GetArrayLength());
        return result;
    }

    public async Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct)
    {
        var playtime = await ReadPlaytimeAsync(access, account, [externalId], null, ct);
        return new(null, playtime.TryGetValue(externalId, out var seconds) ? seconds : null);
    }

    private async Task<Dictionary<string, long>> ReadPlaytimeAsync(string access, string account,
        string[] ids, IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var group in ids.Chunk(100))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://userstats.xboxlive.com/batch");
            request.Headers.TryAddWithoutValidation("Authorization", access);
            request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "2");
            request.Content = JsonContent.Create(new
            {
                arrangebyfield = "xuid",
                stats = group.Select(id => new { name = "MinutesPlayed", titleid = id }),
                xuids = new[] { account }
            });
            var playtime = await ReadResponseAsync(request, "playtime_batch", "Xbox playtime", attempt, ct);
            if (!TryArray(playtime, "statlistscollection", out var lists))
                throw new StoreAccountException("Xbox returned incomplete playtime data.", 502, "playtime_data_missing");
            foreach (var stat in lists.EnumerateArray().SelectMany(list => list.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Array ? stats.EnumerateArray() : []))
            {
                var id = ReadString(stat, "titleid");
                var minutesText = ReadString(stat, "value");
                if (id is not null && long.TryParse(minutesText, out var minutes) && minutes >= 0)
                    result[id] = minutes * 60;
            }
        }
        return result;
    }

    private async Task<XboxProfile> AuthorizeAsync(string access, IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        using var userRequest = AuthRequest("https://user.auth.xboxlive.com/user/authenticate", new
        {
            RelyingParty = "http://auth.xboxlive.com", TokenType = "JWT",
            Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + access }
        });
        var user = await ReadResponseAsync(userRequest, "xbox_user_auth", "Xbox network sign-in", attempt, ct);
        if (ReadString(user, "Token") is not { Length: > 0 } userToken)
            throw new StoreAccountException("Xbox did not return a user token.", 502, "xbox_user_token_missing");

        using var xstsRequest = AuthRequest("https://xsts.auth.xboxlive.com/xsts/authorize", new
        {
            RelyingParty = "http://xboxlive.com", TokenType = "JWT",
            Properties = new { UserTokens = new[] { userToken }, SandboxId = "RETAIL" }
        });
        var xsts = await ReadResponseAsync(xstsRequest, "xbox_xsts", "Xbox account authorization", attempt, ct);
        if (xsts.ValueKind != JsonValueKind.Object || !xsts.TryGetProperty("DisplayClaims", out var displayClaims) ||
            !TryArray(displayClaims, "xui", out var users) || users.GetArrayLength() == 0 ||
            ReadString(xsts, "Token") is not { Length: > 0 } token ||
            ReadString(users[0], "uhs") is not { Length: > 0 } hash ||
            ReadString(users[0], "xid") is not { Length: > 0 } xuid)
            throw new StoreAccountException("Xbox returned incomplete account authorization.", 502, "xbox_xsts_claims_missing");

        return new($"XBL3.0 x={hash};{token}", xuid, ReadString(users[0], "gtg") ?? "Xbox account");
    }

    private static HttpRequestMessage AuthRequest<T>(string url, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: AuthJson) };
        request.Headers.Add("x-xbl-contract-version", "1");
        return request;
    }

    private async Task<JsonElement> ReadResponseAsync(HttpRequestMessage request, string stage, string label,
        IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        attempt?.Record(stage + "_requested");
        try
        {
            using var response = await http.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            attempt?.Record(stage + "_response", status: status);
            if (!response.IsSuccessStatusCode)
            {
                JsonElement body = default;
                try { body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct); }
                catch (JsonException) { }
                catch (NotSupportedException) { }

                var failure = stage == "xbox_xsts" && body.ValueKind == JsonValueKind.Object &&
                    body.TryGetProperty("XErr", out var number) && number.ValueKind == JsonValueKind.Number &&
                    number.TryGetInt64(out var xerr)
                    ? xerr switch
                    {
                        2148916233 => ("xbox_profile_missing", "This Microsoft account does not have an Xbox profile."),
                        2148916238 => ("xbox_family_restriction", "Xbox family settings prevented this account from connecting."),
                        _ => (stage + "_rejected", $"{label} returned HTTP {status}.")
                    }
                    : ReadString(body, "error") switch
                    {
                        "invalid_grant" when stage.StartsWith("microsoft_token_", StringComparison.Ordinal) =>
                            ("microsoft_grant_invalid", "Microsoft rejected the sign-in code or session. Sign in to Xbox again."),
                        "invalid_client" or "unauthorized_client" when stage.StartsWith("microsoft_token_", StringComparison.Ordinal) =>
                            ("microsoft_client_rejected", "Microsoft rejected Nimbi’s Xbox sign-in client."),
                        _ => (stage + "_rejected", $"{label} returned HTTP {status}.")
                    };
                throw new StoreAccountException(failure.Item2, status, failure.Item1, status);
            }

            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new StoreAccountException($"{label} returned unreadable data.", 502, stage + "_invalid_json");
        }
        catch (HttpRequestException)
        {
            throw new StoreAccountException($"{label} could not be reached.", 502, stage + "_network_error");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new StoreAccountException($"{label} timed out.", 504, stage + "_timeout");
        }
    }

    private static bool TryArray(JsonElement element, string property, out JsonElement array)
    {
        array = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out array) &&
            array.ValueKind == JsonValueKind.Array;
    }

    private static string? ReadString(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool TryString(JsonElement e, string key, out string value) { value = ReadString(e, key) ?? ""; return value.Length > 0; }
    private static string[] ReadStrings(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : [];
    private static string[] ReadDetail(JsonElement e, string key) { var value = ReadString(e, key); return value is null ? [] : value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); }
    private static string? ReadImage(JsonElement title, string kind) => title.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array ? images.EnumerateArray().Where(x => ReadString(x, "imageType") == kind).Select(x => ReadString(x, "url")).FirstOrDefault(x => x is not null)?.Replace("http://", "https://") : null;
    private sealed record XboxProfile(string Header, string Xuid, string Gamertag);
}
