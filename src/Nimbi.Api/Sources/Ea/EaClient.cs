using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Ea;

internal sealed class EaClient(HttpClient http) : IStoreAccountClient, IBatchStoreActivityClient
{
    public const string SignInUrl = "https://accounts.ea.com/connect/auth?client_id=ORIGIN_JS_SDK&response_type=token&redirect_uri=nucleus%3Arest&prompt=none";
    public string Provider => "ea";
    public string DisplayName => "EA";

    public string ParseCode(string input)
    {
        var token = input.Trim().Trim('"');
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = token[7..].Trim();
        if (token.StartsWith('{'))
        {
            try { using var json = JsonDocument.Parse(token); token = json.RootElement.GetProperty("access_token").GetString() ?? ""; }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { token = ""; }
        }
        else if (Uri.TryCreate(token, UriKind.Absolute, out var uri) && uri.Fragment.Length > 1)
            token = QueryHelpers.ParseQuery(uri.Fragment[1..]).TryGetValue("access_token", out var value) ? value.ToString() : "";
        if (token.Length is < 24 or > 4096 || token.Any(char.IsWhiteSpace))
            throw new StoreAccountException("Paste your EA access token, JSON response, or complete callback URL.", 400);
        return token;
    }

    public async Task<StoreSession> ExchangeAsync(string code, CancellationToken ct)
    {
        var (account, _) = await ReadLibraryAsync(code, ct);
        return new(code, code, account, "EA account");
    }

    public Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct) =>
        Task.FromResult(new StoreSession(refreshToken, refreshToken, null, null));

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct)
    {
        var (returnedAccount, titles) = await ReadLibraryAsync(access, ct);
        if (returnedAccount != account) throw new StoreAccountException("EA returned a different account.", 502);
        return titles;
    }

    public async Task<IReadOnlyDictionary<string, StoreGameActivity>> GetLibraryActivityAsync(
        string access, string account, IReadOnlyList<string> externalIds, CancellationToken ct)
    {
        var result = new Dictionary<string, StoreGameActivity>(StringComparer.OrdinalIgnoreCase);
        if (externalIds.Count == 0) return result;

        using var identity = await GraphAsync(access, "query { me { player { pd psd } } }", ct);
        var player = identity.RootElement.GetProperty("data").GetProperty("me").GetProperty("player");
        var persona = GetText(player, "psd");
        if (string.IsNullOrWhiteSpace(persona)) throw new StoreAccountException("EA did not return a player persona for activity sync.", 502);

        var offerIds = externalIds.Select(id => JsonSerializer.Serialize(id)).ToArray();
        var offerQuery = $"query {{ legacyOffers(offerIds: [{string.Join(",", offerIds)}], locale: \"DEFAULT\") {{ id achievementSetOverride }} }}";
        using var offersResponse = await GraphAsync(access, offerQuery, ct);
        var sets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var offer in offersResponse.RootElement.GetProperty("data").GetProperty("legacyOffers").EnumerateArray())
        {
            var id = GetText(offer, "id");
            var set = GetText(offer, "achievementSetOverride");
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(set)) sets[id] = set;
        }

        using var owned = await GraphAsync(access,
            "query { me { ownedGameProducts(storefronts: [EA, STEAM, EPIC], locale: \"DEFAULT\", paging: {limit: 9999}, productFound: true, ownershipMethod: [UNKNOWN, ASSOCIATION, PURCHASE, REDEMPTION, GIFT_RECEIPT, ENTITLEMENT_GRANT, DIRECT_ENTITLEMENT, PRE_ORDER_PURCHASE, VAULT, XGP_VAULT, STEAM, STEAM_VAULT, STEAM_SUBSCRIPTION, EPIC, EPIC_VAULT, EPIC_SUBSCRIPTION], type: [DIGITAL_FULL_GAME, PACKAGED_FULL_GAME], downloadableOnly: false, platforms: [PC]) { items { originOfferId product { gameSlug } } } } }", ct);
        var slugs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in owned.RootElement.GetProperty("data").GetProperty("me").GetProperty("ownedGameProducts").GetProperty("items").EnumerateArray())
        {
            var offerId = GetText(item, "originOfferId");
            var slug = GetText(item.GetProperty("product"), "gameSlug");
            if (!string.IsNullOrWhiteSpace(offerId) && !string.IsNullOrWhiteSpace(slug)) slugs[offerId] = slug;
        }

        var playtimeBySlug = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var requestedSlugs = externalIds.Where(slugs.ContainsKey).Select(id => slugs[id]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var chunk in requestedSlugs.Chunk(50))
        {
            var slugJson = string.Join(",", chunk.Select(slug => JsonSerializer.Serialize(slug)));
            using var recent = await GraphAsync(access,
                $"query {{ me {{ recentGames(gameSlugs: [{slugJson}]) {{ items {{ gameSlug totalPlayTimeSeconds }} }} }} }}", ct);
            foreach (var item in recent.RootElement.GetProperty("data").GetProperty("me").GetProperty("recentGames").GetProperty("items").EnumerateArray())
                if (GetText(item, "gameSlug") is { } slug && item.TryGetProperty("totalPlayTimeSeconds", out var seconds) &&
                    seconds.TryGetInt64(out var value) && value >= 0)
                    playtimeBySlug[slug] = Math.Max(playtimeBySlug.GetValueOrDefault(slug), value);
        }

        var achievementSets = sets.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using var concurrency = new SemaphoreSlim(4);
        var achievementTasks = achievementSets.Select(async set =>
        {
            await concurrency.WaitAsync(ct);
            try { return (Set: set, Items: await ReadAchievementsAsync(access, persona, set, ct)); }
            catch (StoreAccountException error) when (error.Status == 404) { return (Set: set, Items: (IReadOnlyList<Achievement>?)null); }
            finally { concurrency.Release(); }
        }).ToArray();
        var achievementResults = await Task.WhenAll(achievementTasks);
        var achievementMap = achievementResults.Where(item => item.Items is not null)
            .ToDictionary(item => item.Set, item => item.Items!, StringComparer.OrdinalIgnoreCase);

        foreach (var id in externalIds)
        {
            achievementMap.TryGetValue(sets.GetValueOrDefault(id, ""), out var achievements);
            long? playtime = slugs.TryGetValue(id, out var slug) && playtimeBySlug.TryGetValue(slug, out var seconds) ? seconds : null;
            if (achievements is not null || playtime is not null)
                result[id] = new StoreGameActivity(achievements, playtime);
        }
        return result;
    }

    public async Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct)
    {
        // EA uses separate identifiers for the offer, player persona, achievement set and game slug.
        var offer = JsonSerializer.Serialize(externalId);
        using var identity = await GraphAsync(access, $"query {{ me {{ player {{ pd psd }} }} legacyOffers(offerIds: [{offer}], locale: \"DEFAULT\") {{ id achievementSetOverride }} }}", ct);
        var data = identity.RootElement.GetProperty("data");
        var player = data.GetProperty("me").GetProperty("player");
        var persona = GetText(player, "psd");
        var pd = GetText(player, "pd");
        // The persisted library query returns me.id, which is not guaranteed to be the player pd.
        // The session is already bound to the library account by StoreConnectionService.
        if (string.IsNullOrWhiteSpace(persona) || string.IsNullOrWhiteSpace(pd))
            throw new StoreAccountException("EA did not return a player persona for activity sync.", 502);
        string? setId = null;
        foreach (var item in data.GetProperty("legacyOffers").EnumerateArray())
            if (string.Equals(GetText(item, "id"), externalId, StringComparison.OrdinalIgnoreCase))
                setId = GetText(item, "achievementSetOverride");

        IReadOnlyList<Achievement>? achievements = null;
        StoreAccountException? achievementError = null;
        if (!string.IsNullOrWhiteSpace(setId))
        {
            try { achievements = await ReadAchievementsAsync(access, persona, setId, ct); }
            catch (StoreAccountException error) { achievementError = error; }
        }

        long? playtime = null;
        StoreAccountException? playtimeError = null;
        try
        {
            // Resolve an offer to a slug; do not match by title, which can associate unrelated games.
            using var owned = await GraphAsync(access, "query { me { ownedGameProducts(storefronts: [EA, STEAM, EPIC], locale: \"DEFAULT\", paging: {limit: 9999}, productFound: true, ownershipMethod: [UNKNOWN, ASSOCIATION, PURCHASE, REDEMPTION, GIFT_RECEIPT, ENTITLEMENT_GRANT, DIRECT_ENTITLEMENT, PRE_ORDER_PURCHASE, VAULT, XGP_VAULT, STEAM, STEAM_VAULT, STEAM_SUBSCRIPTION, EPIC, EPIC_VAULT, EPIC_SUBSCRIPTION], type: [DIGITAL_FULL_GAME, PACKAGED_FULL_GAME], downloadableOnly: false, platforms: [PC]) { items { originOfferId product { gameSlug } } } } }", ct);
            var items = owned.RootElement.GetProperty("data").GetProperty("me").GetProperty("ownedGameProducts").GetProperty("items");
            string? slug = null;
            foreach (var item in items.EnumerateArray())
                if (string.Equals(GetText(item, "originOfferId"), externalId, StringComparison.OrdinalIgnoreCase))
                    slug = GetText(item.GetProperty("product"), "gameSlug");
            if (!string.IsNullOrWhiteSpace(slug))
            {
                using var recent = await GraphAsync(access, $"query {{ me {{ recentGames(gameSlugs: [{JsonSerializer.Serialize(slug)}]) {{ items {{ gameSlug totalPlayTimeSeconds }} }} }} }}", ct);
                foreach (var item in recent.RootElement.GetProperty("data").GetProperty("me").GetProperty("recentGames").GetProperty("items").EnumerateArray())
                    if (string.Equals(GetText(item, "gameSlug"), slug, StringComparison.OrdinalIgnoreCase) &&
                        item.TryGetProperty("totalPlayTimeSeconds", out var seconds) && seconds.TryGetInt64(out var value) && value >= 0)
                        playtime = Math.Max(playtime ?? 0, value);
            }
        }
        catch (StoreAccountException error) { playtimeError = error; }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        { playtimeError = new StoreAccountException("EA returned incomplete playtime data.", 502); }
        if (achievements is null && playtime is null)
            throw achievementError ?? playtimeError ?? new StoreAccountException("EA has no activity data for this game.", 404);
        return new(achievements, playtime);
    }

    private async Task<JsonDocument> GraphAsync(string token, string query, CancellationToken ct)
    {
        var url = QueryHelpers.AddQueryString("https://service-aggregation-layer.juno.ea.com/graphql", "query", query);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if ((int)response.StatusCode is 401 or 403) throw new StoreAccountException("Your EA session expired. Reconnect EA.", 401);
        if (!response.IsSuccessStatusCode) throw new StoreAccountException($"EA activity service returned HTTP {(int)response.StatusCode}.", 502);
        try
        {
            var result = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            if (result.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            { result.Dispose(); throw new StoreAccountException("EA rejected the activity query; the session may have expired or the service changed.", 502); }
            return result;
        }
        catch (JsonException) { throw new StoreAccountException("EA returned unreadable activity data.", 502); }
    }

    private async Task<IReadOnlyList<Achievement>> ReadAchievementsAsync(string token, string persona, string set, CancellationToken ct)
    {
        var url = $"https://achievements.gameservices.ea.com/achievements/personas/{Uri.EscapeDataString(persona)}/{Uri.EscapeDataString(set)}/all?lang=en_US&metadata=true";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if ((int)response.StatusCode is 401 or 403) throw new StoreAccountException("Your EA session expired. Reconnect EA.", 401);
        if (!response.IsSuccessStatusCode) throw new StoreAccountException($"EA achievements returned HTTP {(int)response.StatusCode}.", 502);
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            if (json.RootElement.ValueKind != JsonValueKind.Object || json.RootElement.TryGetProperty("error", out _))
                throw new StoreAccountException("EA returned incomplete achievement data.", 502);
            var result = new List<Achievement>();
            foreach (var entry in json.RootElement.EnumerateObject())
            {
                var item = entry.Value;
                if (item.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(GetText(item, "name")))
                    throw new StoreAccountException("EA returned incomplete achievement data.", 502);
                var unlocked = item.TryGetProperty("complete", out var complete) && complete.ValueKind == JsonValueKind.True;
                var hidden = item.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True;
                DateTimeOffset? date = null;
                if (unlocked && item.TryGetProperty("u", out var u) && u.TryGetInt64(out var timestamp) && timestamp > 0 && timestamp <= 253402300799)
                    date = DateTimeOffset.FromUnixTimeSeconds(timestamp);
                var percent = unlocked ? 100 : 0;
                if (!unlocked && item.TryGetProperty("p", out var p) && item.TryGetProperty("t", out var t) && p.TryGetDouble(out var progress) && t.TryGetDouble(out var total) && total > 0)
                    percent = (int)Math.Clamp(progress / total * 100, 0, 100);
                result.Add(new(entry.Name, GetText(item, "name")!, GetText(item, "desc") ?? "", unlocked, percent, date, hidden));
            }
            return result;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        { throw new StoreAccountException("EA returned unreadable achievement data.", 502); }
    }

    private static string? GetText(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<(string Account, IReadOnlyList<ImportedTitle> Titles)> ReadLibraryAsync(string token, CancellationToken ct)
    {
        var games = new Dictionary<string, ImportedTitle>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        string? cursor = "0", account = null;
        while (cursor is not null)
        {
            if (!seen.Add(cursor) || seen.Count > 1000) throw new StoreAccountException("EA returned a repeated or excessive library page.", 502);
            var variables = JsonSerializer.Serialize(new { isMac = false, addFieldsToPreloadGames = true, locale = "en", limit = 500, next = cursor, type = new[] { "DIGITAL_FULL_GAME", "PACKAGED_FULL_GAME" }, entitlementEnabled = true, storefronts = new[] { "EA", "STEAM", "EPIC" }, ownershipMethods = new[] { "UNKNOWN", "ASSOCIATION", "PURCHASE", "REDEMPTION", "GIFT_RECEIPT", "ENTITLEMENT_GRANT", "DIRECT_ENTITLEMENT", "PRE_ORDER_PURCHASE", "VAULT", "XGP_VAULT", "STEAM", "STEAM_VAULT", "STEAM_SUBSCRIPTION", "EPIC", "EPIC_VAULT", "EPIC_SUBSCRIPTION" }, platforms = new[] { "PC" } });
            var extensions = "{\"persistedQuery\":{\"version\":1,\"sha256Hash\":\"779f1cd1355699752e20c0b3877847f4e3010ef5de131c248e98f8eff84f0718\"}}";
            var url = QueryHelpers.AddQueryString("https://service-aggregation-layer.juno.ea.com/graphql", new Dictionary<string, string?> { ["operationName"] = "getPreloadedOwnedGames", ["variables"] = variables, ["extensions"] = extensions });
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);
            if ((int)response.StatusCode is 401 or 403) throw new StoreAccountException("Your EA session expired or was rejected. Reconnect with a fresh access token.", 401);
            if (!response.IsSuccessStatusCode) throw new StoreAccountException($"EA library service returned HTTP {(int)response.StatusCode}.", 502);
            try
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
                var root = json.RootElement;
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                    throw new StoreAccountException("EA rejected the library query; its service may have changed.", 502);
                var me = root.GetProperty("data").GetProperty("me");
                var id = me.GetProperty("id").GetString();
                if (string.IsNullOrWhiteSpace(id) || (account is not null && account != id)) throw new StoreAccountException("EA returned an inconsistent account ID.", 502);
                account = id;
                var page = me.GetProperty("ownedGameProducts");
                foreach (var item in page.GetProperty("items").EnumerateArray())
                {
                    var external = item.TryGetProperty("originOfferId", out var offer) ? offer.GetString() : null;
                    if (string.IsNullOrWhiteSpace(external)) external = item.GetProperty("id").GetString();
                    var product = item.GetProperty("product");
                    var title = product.TryGetProperty("name", out var name) ? name.GetString() : null;
                    if (string.IsNullOrWhiteSpace(title) && product.TryGetProperty("baseItem", out var baseItem) && baseItem.ValueKind == JsonValueKind.Object && baseItem.TryGetProperty("title", out var baseTitle)) title = baseTitle.GetString();
                    if (string.IsNullOrWhiteSpace(external) || string.IsNullOrWhiteSpace(title)) continue;
                    title = title.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
                    games.TryAdd(external, new(title, [], [], [], null, new Artwork(null, null), new("pc", "ea", CopyFormat.Digital, 0, null, DateTimeOffset.UtcNow, external, null, null, null, HasPlaytime: false)));
                }
                cursor = page.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
                if (string.IsNullOrWhiteSpace(cursor)) cursor = null;
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw new StoreAccountException("EA returned incomplete or unreadable library data.", 502); }
        }
        return (account!, games.Values.ToArray());
    }
}
