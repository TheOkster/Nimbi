using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Ubisoft;

public static class UbisoftSignIn
{
    public const string Url = "https://connect.ubisoft.com/login?appId=f68a4bb5-608a-4ff2-8123-be8ef797e0a6&genomeId=954e66a0-be1b-4aa0-9690-fb75201e4e9e&lang=en-US&nextUrl=https%3A%2F%2Fconnect.ubisoft.com%2F";
}

internal sealed class UbisoftClient(HttpClient http) : IStoreAccountClient, ITemporaryStoreSession
{
    private const string Api = "https://public-ubiservices.ubi.com";
    private const string AppId = "f68a4bb5-608a-4ff2-8123-be8ef797e0a6";
    private const string LibraryQuery = """
        query NimbiUbisoftLibrary {
          viewer { id games(filterBy: {isOwned: true}) { nodes {
            spaceId name avatarUrl backgroundUrl
            viewer { meta { lastPlayedDate ownedPlatformGroups { type } } }
          } } }
        }
        """;
    private const string AchievementsQuery = """
        query NimbiUbisoftAchievements {
          game(spaceId: "__SPACE_ID__") { viewer { meta { achievements {
            totalCount nodes { id title description viewer { meta { completionDate isCompleted } } }
          } } } }
        }
        """;

    // The connection service serializes exchanges and saves each rotated ticket before doing
    // further network work. Reuse the short-lived session rather than rotating for every game.
    private Session? _current;
    private string? _previousTicket;
    private StoreSession? _temporary;
    public bool HasTemporarySession => _temporary is not null && _current?.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2);
    public StoreSession? TemporarySession => HasTemporarySession ? _temporary : null;
    public void ClearTemporarySession() { _temporary = null; _current = null; _previousTicket = null; }

    public string Provider => "ubisoft";
    public string DisplayName => "Ubisoft Connect";

    public string ParseCode(string input)
    {
        var value = input.Trim();
        if (value.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(value);
                if (IsTicket(Text(doc.RootElement, "ticket")) &&
                    Guid.TryParse(Text(doc.RootElement, "sessionId"), out _) &&
                    Guid.TryParse(Text(doc.RootElement, "userId"), out _)) return value;
                value = Text(doc.RootElement, "rememberMeTicket") ?? "";
            }
            catch (JsonException) { value = ""; }
        }
        if (!IsTicket(value)) throw new StoreAccountException("Paste the Ubisoft remember-me ticket from your own sign-in, not your password.", 400);
        return value;
    }

    public async Task<StoreSession> ExchangeAsync(string code, CancellationToken ct)
    {
        _temporary = null;
        if (!code.StartsWith('{')) return await RefreshAsync(code, ct);
        using var doc = JsonDocument.Parse(code);
        var body = doc.RootElement;
        var remember = Text(body, "rememberMeTicket");
        if (IsTicket(remember)) return await RefreshAsync(remember!, ct);
        var ticket = Text(body, "ticket")!;
        var session = Guid.Parse(Text(body, "sessionId")!);
        var user = Guid.Parse(Text(body, "userId")!);
        _current = new(ticket, "", session, user, Text(body, "nameOnPlatform"),
            DateTimeOffset.UtcNow.AddMinutes(30));
        var access = $"{session:D}:{ticket}";
        // Validate the session before exposing it to the rest of the app.
        using var validation = await GraphAsync(access, "query { viewer { id } }", null, ct);
        if (!Guid.TryParse(Text(Field(Field(validation.RootElement, "data"), "viewer"), "id"), out var returned) || returned != user)
            throw new StoreAccountException("Ubisoft could not validate this session.", 502);
        return _temporary = new(access, null, user.ToString("D"), Text(body, "nameOnPlatform"));
    }

    public async Task<StoreSession> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        if (!IsTicket(refreshToken)) throw Expired();
        if (_current is { } active && (refreshToken == active.RefreshToken || refreshToken == _previousTicket))
        {
            if (active.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return active.ToStoreSession();
            if (refreshToken != active.RefreshToken) throw Expired(); // Never replay a consumed ticket.
        }

        using var request = Request("/v3/profiles/sessions", "rm_v1", refreshToken, new { rememberMe = true });
        using var doc = await SendAsync(request, ct);
        var body = doc.RootElement;
        var access = Text(body, "ticket");
        var next = Text(body, "rememberMeTicket");
        if (!IsTicket(access) || !IsTicket(next) || !Guid.TryParse(Text(body, "sessionId"), out var sessionId) ||
            !Guid.TryParse(Text(body, "userId") ?? Text(body, "profileId"), out var user))
            throw new StoreAccountException("Ubisoft did not return a reusable session. Sign in with Remember me enabled.", 502);
        _previousTicket = refreshToken;
        _current = new(access!, next!, sessionId, user, Text(body, "nameOnPlatform"),
            Date(body, "expiration") ?? DateTimeOffset.UtcNow.AddMinutes(15));
        return _current.ToStoreSession();
    }

    public async Task<IReadOnlyList<ImportedTitle>> GetLibraryAsync(string access, string account, CancellationToken ct)
    {
        using var doc = await GraphAsync(access, LibraryQuery, null, ct);
        var viewer = Field(Field(doc.RootElement, "data"), "viewer");
        if (!Guid.TryParse(Text(viewer, "id"), out var user) || user.ToString("D") != account)
            throw new StoreAccountException("Ubisoft returned a library for a different account.", 502);
        var nodes = Field(Field(viewer, "games"), "nodes");
        if (nodes.ValueKind != JsonValueKind.Array)
            throw new StoreAccountException("Ubisoft did not return a readable owned-games list.", 502);
        var result = new Dictionary<Guid, ImportedTitle>();
        foreach (var game in nodes.EnumerateArray())
        {
            var meta = Field(Field(game, "viewer"), "meta");
            var platforms = Field(meta, "ownedPlatformGroups");
            if (!Guid.TryParse(Text(game, "spaceId"), out var id) || Text(game, "name") is not { } name ||
                string.IsNullOrWhiteSpace(name)) continue;
            // Don't attribute console licenses and linked console activity to an owned Ubisoft PC copy.
            if (!HasPcPlatform(platforms)) continue;
            result.TryAdd(id, new(name.Trim(), [], [], [], null,
                new Artwork(null, Image(game, "backgroundUrl") ?? Image(game, "avatarUrl")),
                new("pc", "ubisoft-connect", CopyFormat.Digital, 0, Date(meta, "lastPlayedDate"),
                    DateTimeOffset.UtcNow, id.ToString("D"), null, null, null, HasPlaytime: false)));
        }
        var titles = result.Values.ToArray();
        if (nodes.GetArrayLength() > 0 && result.Count == 0)
            throw new StoreAccountException("Ubisoft returned games, but none could be identified as PC titles. Your library was kept.", 502);
        await AddPlaytimeAsync(titles, access, user, ct);
        return titles;
    }

    private async Task AddPlaytimeAsync(ImportedTitle[] titles, string access, Guid account, CancellationToken ct)
    {
        var (sessionId, ticket) = ReadAccess(access);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(15));
        using var limiter = new SemaphoreSlim(3);
        await Task.WhenAll(titles.Select(async (title, index) =>
        {
            try
            {
                await limiter.WaitAsync(budget.Token);
                try
                {
                    var game = Guid.Parse(title.Copy.ExternalId);
                    using var request = Request($"/v1/profiles/{account:D}/statscard?spaceId={game:D}", "Ubi_v1", ticket);
                    request.Headers.Add("Ubi-SessionId", sessionId.ToString("D"));
                    request.Headers.Add("Ubi-RequestedPlatformType", "uplay");
                    using var stats = await SendAsync(request, budget.Token, allowMissingStats: true);
                    if (ReadPlaytime(stats.RootElement, game) is not { } seconds) return;
                    titles[index] = title with { Copy = title.Copy with { PlaytimeSeconds = seconds, HasPlaytime = true } };
                }
                finally { limiter.Release(); }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (StoreAccountException) { /* An unavailable time must not block ownership import. */ }
        }));
    }

    internal static long? ReadPlaytime(JsonElement payload, Guid game)
    {
        var cards = Field(payload, "Statscards");
        if (cards.ValueKind != JsonValueKind.Array) return null;
        long? total = null;
        foreach (var card in cards.EnumerateArray())
        {
            if (!string.Equals(Text(card, "format"), "LongTimespan", StringComparison.OrdinalIgnoreCase)) continue;
            static string Normalize(string? value) => new((value ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            var name = Normalize(Text(card, "displayName"));
            var stat = Normalize(Text(card, "statName"));
            static bool IsTotal(string value) => value is "playtime" or "timeplayed" or "totalplaytime" or "totaltimeplayed" or "totalduration" or "totalplaytimeseconds";
            if (!IsTotal(name) && !IsTotal(stat)) continue;
            var value = Field(card, "value");
            if (value.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
                !decimal.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) || amount < 0) continue;
            var unit = Text(card, "unit")?.ToLowerInvariant();
            // This title's duration card is known to report milliseconds under an Hours label.
            if (game == new Guid("4b20d5ee-461e-4d27-8c56-e258577c5ed3") && stat == "totalduration" && unit == "hours")
                unit = "milliseconds";
            try
            {
                var seconds = unit switch
                {
                    "seconds" => amount, "minutes" => amount * 60, "hours" => amount * 3600,
                    "milliseconds" or "miliseconds" => amount / 1000, _ => -1
                };
                if (seconds >= 0 && seconds <= long.MaxValue)
                    total = Math.Max(total ?? 0, (long)seconds);
            }
            catch (OverflowException) { /* Unusable duration. */ }
        }
        return total;
    }


    public async Task<StoreGameActivity> GetGameActivityAsync(string access, string account, string externalId, CancellationToken ct)
    {
        if (!Guid.TryParse(externalId, out var spaceId)) throw new StoreAccountException("Invalid Ubisoft game ID.", 400);
        using var doc = await GraphAsync(access, AchievementsQuery.Replace("__SPACE_ID__", spaceId.ToString("D")), null, ct);
        var game = Field(Field(doc.RootElement, "data"), "game");
        var achievements = Field(Field(Field(game, "viewer"), "meta"), "achievements");
        var nodes = Field(achievements, "nodes");
        if (game.ValueKind == JsonValueKind.Null || Int(achievements, "totalCount") == 0)
            throw new StoreAccountException("Ubisoft has no achievement data for this game.", 404);
        if (nodes.ValueKind != JsonValueKind.Array || Int(achievements, "totalCount") != nodes.GetArrayLength())
            throw new StoreAccountException("Ubisoft returned an incomplete achievements list.", 502);
        var result = new Dictionary<string, Achievement>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes.EnumerateArray())
        {
            var id = Text(node, "id");
            var title = Text(node, "title");
            var state = Field(Field(node, "viewer"), "meta");
            var completed = Field(state, "isCompleted");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title) ||
                completed.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new StoreAccountException("Ubisoft returned an unreadable achievement.", 502);
            var unlocked = completed.GetBoolean();
            result.TryAdd(id, new(id, title, Text(node, "description") ?? "", unlocked,
                unlocked ? 100 : 0, unlocked ? Date(state, "completionDate") : null));
        }
        if (result.Count != nodes.GetArrayLength())
            throw new StoreAccountException("Ubisoft returned duplicate achievements.", 502);
        return new(result.Values.ToArray());
    }

    private async Task<JsonDocument> GraphAsync(string access, string query, object? variables, CancellationToken ct)
    {
        var (sessionId, ticket) = ReadAccess(access);
        using var request = Request("/v1/profiles/me/uplay/graphql", "Ubi_v1", ticket, new { query, variables });
        request.Headers.Add("Ubi-SessionId", sessionId.ToString("D"));
        var doc = await SendAsync(request, ct);
        var errors = Field(doc.RootElement, "errors");
        if (errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() == 0) return doc;
        var expired = errors.EnumerateArray().Any(error => Text(Field(error, "extensions"), "code")
            is "INVALID_TICKET" or "UNAUTHORIZED_USER" or "UNAUTHENTICATED");
        doc.Dispose();
        if (expired)
        {
            if (_current?.SessionId == sessionId) _current = _current with { ExpiresAt = DateTimeOffset.MinValue };
            throw Expired();
        }
        throw new StoreAccountException("Ubisoft rejected the library or activity query. Its service may have changed.", 502);
    }

    private static (Guid SessionId, string Ticket) ReadAccess(string access)
    {
        var split = access.IndexOf(':');
        if (split < 0 || !Guid.TryParse(access[..split], out var sessionId) || !IsTicket(access[(split + 1)..]))
            throw Expired();
        return (sessionId, access[(split + 1)..]);
    }

    private static HttpRequestMessage Request(string path, string scheme, string ticket, object? body = null)
    {
        var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, Api + path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Authorization = new AuthenticationHeaderValue(scheme, "t=" + ticket);
        request.Headers.Add("Ubi-AppId", AppId);
        request.Headers.Add("Ubi-LocaleCode", "en-US");
        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken ct, bool allowMissingStats = false)
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            if (allowMissingStats && status is 404 or 412 or 204) return JsonDocument.Parse("{}");
            if (status is 401 or 403) throw Expired();
            if (status == 429) throw new StoreAccountException("Ubisoft is rate-limiting requests. Try again later.", 429);
            if (!response.IsSuccessStatusCode) throw new StoreAccountException($"Ubisoft returned HTTP {status}.", 502);
            using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new StoreAccountException("Ubisoft did not respond in time.", 502); }
        catch (HttpRequestException)
        { throw new StoreAccountException("Nimbi could not reach Ubisoft.", 502); }
        catch (JsonException)
        { throw new StoreAccountException("Ubisoft returned unreadable data.", 502); }
    }

    private static StoreAccountException Expired() => new("Ubisoft rejected the session. Reconnect in Settings.", 401);
    private static bool IsTicket(string? value) => value is { Length: >= 32 and <= 8192 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+' or '/' or '=');
    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;
    private static bool HasPcPlatform(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            return value.EnumerateArray().Any(HasPcPlatform);
        return Text(value, "type")?.ToUpperInvariant() is "PC" or "UPLAY" or "UBISOFT_CONNECT";
    }
    private static string? Text(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static int? Int(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var n) ? n : null;
    private static DateTimeOffset? Date(JsonElement obj, string key) =>
        DateTimeOffset.TryParse(Text(obj, key), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    private static string? Image(JsonElement obj, string key) =>
        Uri.TryCreate(Text(obj, key), UriKind.Absolute, out var url) && url.Scheme == "https" &&
        url.Host == "ubiservices.cdn.ubi.com" && url.UserInfo.Length == 0 && url.IsDefaultPort ? url.AbsoluteUri : null;

    private sealed record Session(string Access, string RefreshToken, Guid SessionId, Guid UserId, string? Name, DateTimeOffset ExpiresAt)
    {
        public StoreSession ToStoreSession() => new($"{SessionId:D}:{Access}", RefreshToken, UserId.ToString("D"), Name);
    }
}
