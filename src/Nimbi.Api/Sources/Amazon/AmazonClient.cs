using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Amazon;

internal sealed class AmazonClient(HttpClient http) : IDiagnosedStoreAccountClient
{
    private const string UserAgent = "com.amazon.agslauncher.win/3.0.9202.1";
    private static readonly JsonSerializerOptions ProviderJson = new();
    public string Provider => "amazon";
    public string DisplayName => "Amazon Games";

    private sealed record SignInData(string Code, string Verifier, string Serial, string ClientId);
    private sealed record SavedSession(string RefreshToken, string Serial);
    private sealed record AccessSession(string AccessToken, string Serial);

    public string ParseCode(string input)
    {
        try
        {
            var data = JsonSerializer.Deserialize<SignInData>(input);
            if (data is { Code.Length: > 0 and <= 4096, Verifier.Length: >= 43 and <= 128,
                Serial.Length: 32, ClientId.Length: > 0 and <= 256 } &&
                data.Serial.All(Uri.IsHexDigit) && data.ClientId.All(Uri.IsHexDigit) &&
                data.Verifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~'))
                return input;
        }
        catch (JsonException) { }
        throw new StoreAccountException("Amazon sign-in could not be completed. Please sign in again.", 400, "signin_invalid");
    }

    public Task<StoreSession> ExchangeAsync(string code, CancellationToken ct) => ExchangeAsync(code, ct, null);
    public async Task<StoreSession> ExchangeAsync(string code, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt)
    {
        var data = JsonSerializer.Deserialize<SignInData>(code)!;
        var body = new
        {
            auth_data = new { authorization_code = data.Code, client_domain = "DeviceLegacy", client_id = data.ClientId,
                code_algorithm = "SHA-256", code_verifier = data.Verifier, use_global_authentication = false },
            registration_data = new { app_name = "AGSLauncher for Windows", app_version = "1.0.0", device_model = "Windows",
                device_name = (string?)null, device_serial = data.Serial, device_type = "A2UMVHOX7UP4V7",
                domain = "Device", os_version = "10.0.19044.0" },
            requested_extensions = new[] { "customer_info", "device_info" },
            requested_token_type = new[] { "bearer", "mac_dms" }, user_context_map = new { }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.amazon.com/auth/register") { Content = JsonContent.Create(body) };
        var response = await SendAsync(req, "device_registration", attempt, ct);
        if (!TryObject(response, "response", out var wrapper) || !TryObject(wrapper, "success", out var success) ||
            !TryObject(success, "tokens", out var tokens) || !TryObject(tokens, "bearer", out var bearer) ||
            GetString(bearer, "access_token") is not { Length: > 0 } access ||
            GetString(bearer, "refresh_token") is not { Length: > 0 } refresh)
            throw new StoreAccountException("Amazon returned an incomplete session.", 502, "session_incomplete");
        var profile = await ProfileAsync(access, attempt, ct);
        return new(JsonSerializer.Serialize(new AccessSession(access, data.Serial)),
            JsonSerializer.Serialize(new SavedSession(refresh, data.Serial)), profile.Id, profile.Name);
    }

    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) => RefreshAsync(refreshToken, ct, null);
    public async Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt)
    {
        SavedSession saved;
        try { saved = JsonSerializer.Deserialize<SavedSession>(refreshToken) ?? throw new JsonException(); }
        catch (JsonException) { throw new StoreAccountException("Sign in to Amazon Games again.", 401, "session_invalid"); }
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.amazon.com/auth/token")
        {
            Content = JsonContent.Create(new { source_token = saved.RefreshToken, source_token_type = "refresh_token",
                requested_token_type = "access_token", app_name = "AGSLauncher for Windows", app_version = "1.0.0" })
        };
        var token = await SendAsync(req, "session_refresh", attempt, ct);
        var access = GetString(token, "access_token") ?? throw new StoreAccountException("Amazon returned an incomplete session.", 502, "session_incomplete");
        return new(JsonSerializer.Serialize(new AccessSession(access, saved.Serial)), null, null, null);
    }

    public Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct) => GetLibraryAsync(access, account, ct, null);
    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt)
    {
        AccessSession session;
        try { session = JsonSerializer.Deserialize<AccessSession>(access) ?? throw new JsonException(); }
        catch (JsonException) { throw new StoreAccountException("Amazon session is invalid.", 401, "session_invalid"); }
        var profile = await ProfileAsync(session.AccessToken, attempt, ct);
        if (!string.Equals(profile.Id, account, StringComparison.Ordinal))
            throw new StoreAccountException("Amazon returned a different account. Reconnect in Settings.", 401, "session_account_mismatch");
        var result = new Dictionary<string, ImportedTitle>(StringComparer.OrdinalIgnoreCase);
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        var hardwareHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session.Serial)));
        string? next = null;
        var pages = 0;
        do
        {
            if (++pages > 1000) throw new StoreAccountException("Amazon library pagination exceeded the limit.", 502, "pagination_limit");
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://gaming.amazon.com/api/distribution/entitlements")
            {
                Content = JsonContent.Create(new { Operation = "GetEntitlements", clientId = "Sonic",
                    syncPoint = (string?)null, nextToken = next, maxResults = 50, productIdFilter = (string?)null,
                    keyId = "d5dc8b8b-86c8-4fc4-ae93-18c0def5314d", hardwareHash }, options: ProviderJson)
            };
            req.Headers.TryAddWithoutValidation("x-amzn-token", session.AccessToken);
            req.Headers.TryAddWithoutValidation("X-Amz-Target", "com.amazon.animusdistributionservice.entitlement.AnimusEntitlementsService.GetEntitlements");
            req.Content.Headers.TryAddWithoutValidation("Content-Encoding", "amz-1.0");
            var page = await SendAsync(req, "entitlements_page", attempt, ct);
            if (!page.TryGetProperty("entitlements", out var items) || items.ValueKind != JsonValueKind.Array)
                throw new StoreAccountException("Amazon returned an incomplete library.", 502, "entitlements_incomplete");
            foreach (var item in items.EnumerateArray())
            {
                if (!TryObject(item, "product", out var product)) continue;
                var id = GetString(product, "id");
                var title = GetString(product, "title");
                var line = GetString(product, "productLine");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title) || line == "Twitch:FuelEntitlement") continue;
                var copy = new ImportedCopy("pc", "amazon-games", CopyFormat.Digital, 0, null, DateTimeOffset.UtcNow,
                    id, null, null, null, HasPlaytime: false);
                result.TryAdd(id, new ImportedTitle(title.Trim(), [], [], [], null, Artwork.None, copy));
            }
            attempt?.Record("entitlements_page_parsed", read: items.GetArrayLength(), total: result.Count);
            next = GetString(page, "nextToken");
            if (!string.IsNullOrEmpty(next) && !seenTokens.Add(next))
                throw new StoreAccountException("Amazon returned repeated library pages.", 502, "pagination_repeated");
        } while (!string.IsNullOrEmpty(next));
        attempt?.Record("entitlements_parsed", result.Count == 0 ? "empty" : null, read: result.Count, total: pages);
        return result.Values.ToArray();
    }

    public Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct) =>
        throw new StoreAccountException("Amazon Games activity sync is unavailable.", 404, "activity_unavailable");

    private async Task<(string Id, string? Name)> ProfileAsync(string access, IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.amazon.com/user/profile");
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + access);
        var profile = await SendAsync(req, "profile", attempt, ct);
        return (GetString(profile, "user_id") ?? throw new StoreAccountException("Amazon returned an incomplete profile.", 502, "profile_incomplete"),
            GetString(profile, "name"));
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage req, string stage, IntegrationDiagnostics.Attempt? attempt, CancellationToken ct)
    {
        attempt?.Record(stage + "_started");
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        try
        {
            using var response = await http.SendAsync(req, ct);
            attempt?.Record(stage + "_response", status: (int)response.StatusCode);
            if (!response.IsSuccessStatusCode)
                throw new StoreAccountException($"Amazon Games could not complete the request (HTTP {(int)response.StatusCode}).",
                    (int)response.StatusCode, stage + "_rejected", (int)response.StatusCode);
            try { return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct); }
            catch (JsonException) { throw new StoreAccountException("Amazon returned unreadable data.", 502, stage + "_invalid_json"); }
        }
        catch (HttpRequestException) { throw new StoreAccountException("Amazon Games could not be reached.", 502, stage + "_network_error"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new StoreAccountException("Amazon Games took too long to respond.", 504, stage + "_timeout"); }
    }

    private static bool TryObject(JsonElement value, string key, out JsonElement result)
    {
        result = default;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out result) && result.ValueKind == JsonValueKind.Object;
    }

    private static string? GetString(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;
}
