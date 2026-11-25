using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Steam;

internal sealed record SteamMetadataFailure(string Title, uint AppId, string Reason);
internal sealed record SteamMetadataResult(int Enriched, int Skipped, IReadOnlyList<string> Unmatched,
    IReadOnlyList<SteamMetadataFailure> Failures);
internal sealed class SteamStoreException(string message, int status) : Exception(message)
{
    public int Status { get; } = status;
}

internal sealed class SteamStoreMetadata(
    IHttpClientFactory clients, IGameRepository library, ILogger<SteamStoreMetadata> logger)
{
    public const int MaxBatchSize = 10;
    private static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);
    private long? _lastRequest;

    public async Task<SteamMetadataResult> EnrichAsync(
        IReadOnlyList<Guid> ids, uint? explicitAppId, CancellationToken cancellationToken)
    {
        var enriched = 0;
        var skipped = 0;
        var unmatched = new List<string>();
        var failures = new List<SteamMetadataFailure>();
        foreach (var id in ids.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = await library.GetAsync(id, cancellationToken);
            if (game is null || game.Metadata?.SteamAppId is > 0)
            {
                skipped++;
                continue;
            }

            var ownedAppIds = game.Copies.Where(copy => copy.SourceId.Equals("steam", StringComparison.OrdinalIgnoreCase))
                .Select(copy => ParseId(copy.ExternalId)).OfType<uint>().Distinct().ToArray();
            if (explicitAppId is { } chosen && ownedAppIds.Length > 0 && !ownedAppIds.Contains(chosen))
                throw new SteamStoreException("Use a Steam App ID attached to this game.", 400);

            var appId = explicitAppId ?? (ownedAppIds.Length == 1 ? ownedAppIds[0] : null);
            if (appId is null)
            {
                unmatched.Add(game.Title);
                continue;
            }

            StoreDetails? details;
            try
            {
                details = await ReadAsync(appId.Value, cancellationToken);
            }
            catch (SteamStoreException error) when (error.Status != 429)
            {
                failures.Add(new(game.Title, appId.Value, error.Message));
                skipped++;
                continue;
            }
            if (details is null) unmatched.Add(game.Title);
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
                var storeAppId = details.AppId == appId.Value ? (uint?)null : details.AppId;
                if (library.ApplySteamMetadata(id, appId.Value, ToPatch(details), storeAppId)) enriched++;
                else skipped++;
            }
        }
        return new(enriched, skipped, unmatched, failures);
    }

    public static uint? ParseStoreReference(string reference)
    {
        reference = reference.Trim();
        if (ParseId(reference) is { } id) return id;
        if (!Uri.TryCreate(reference, UriKind.Absolute, out var url) ||
            url.Scheme is not ("https" or "http") ||
            url.Host != "store.steampowered.com" || !url.IsDefaultPort || url.UserInfo.Length > 0)
            return null;
        var parts = url.AbsolutePath.Split('/');
        return parts.Length >= 3 && parts[1] == "app" ? ParseId(parts[2]) : null;
    }

    private static uint? ParseId(string? value) =>
        uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private async Task<StoreDetails?> ReadAsync(uint appId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await PaceRequestAsync(cancellationToken);
            var key = appId.ToString(CultureInfo.InvariantCulture);
            using var client = clients.CreateClient("SteamStore");
            using var response = await client.GetAsync($"api/appdetails?appids={key}&l=english&cc=us", cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamStoreException("The Steam Store is rate limiting requests. Try again shortly.", 429);
            if (!response.IsSuccessStatusCode)
                throw new SteamStoreException($"The Steam Store returned HTTP {(int)response.StatusCode}.", 502);
            if (response.Content.Headers.ContentType?.MediaType == "text/html")
            {
                logger.LogWarning("Steam Store returned HTML with HTTP {StatusCode} for App ID {AppId}.",
                    (int)response.StatusCode, appId);
                throw new SteamStoreException(
                    "The Steam Store returned a web page instead of game metadata.", 502);
            }

            var data = await response.Content.ReadFromJsonAsync<Dictionary<string, StoreResult?>>(StoreJson, cancellationToken);
            if (data is null || !data.TryGetValue(key, out var result) || result?.Success is null)
                throw new JsonException("Missing Steam Store result.");
            if (result.Success == false) return null;

            if (result.Data.ValueKind != JsonValueKind.Object)
                throw new JsonException("Missing Steam Store metadata.");
            var details = result.Data.Deserialize<StoreDetails>(StoreJson);
            if (details?.AppId is null or 0)
                throw new JsonException("The metadata did not include a Steam App ID.");
            if (details.AppId != appId &&
                !await StorePageConfirmsAliasAsync(client, key, details.AppId, cancellationToken))
                throw new SteamStoreException(
                    $"Steam returned metadata for App ID {details.AppId}, but the requested store page did not redirect there.", 502);
            return details;
        }
        catch (HttpRequestException)
        {
            throw new SteamStoreException("Nimbi could not reach the Steam Store. Try again shortly.", 502);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SteamStoreException("The Steam Store took too long to respond. Try again shortly.", 504);
        }
        catch (JsonException error)
        {
            logger.LogWarning("Could not read Steam Store metadata for App ID {AppId}: {Error}", appId, error.Message);
            var reason = error.Path switch
            {
                null => error.Message,
                "$" => "The Steam Store response could not be read as game metadata.",
                var field => $"The Steam Store returned an invalid value at {field}."
            };
            throw new SteamStoreException(reason, 502);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> StorePageConfirmsAliasAsync(HttpClient client, string requestedId,
        uint returnedId, CancellationToken cancellationToken)
    {
        await PaceRequestAsync(cancellationToken);
        var page = new Uri(client.BaseAddress!, $"app/{requestedId}/?l=english&cc=us");
        using var response = await client.GetAsync(page, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new SteamStoreException("The Steam Store is rate limiting requests. Try again shortly.", 429);
        if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) ||
            response.Headers.Location is not { } location ||
            !Uri.TryCreate(page, location, out var target))
            return false;

        // Require Steam's own HTTPS app page to redirect directly to the ID returned by its API.
        return target.Scheme == Uri.UriSchemeHttps && ParseStoreReference(target.AbsoluteUri) == returnedId;
    }

    private async Task PaceRequestAsync(CancellationToken cancellationToken)
    {
        if (_lastRequest is { } previous)
        {
            var wait = TimeSpan.FromMilliseconds(1600) - System.Diagnostics.Stopwatch.GetElapsedTime(previous);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
        }
        _lastRequest = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private static GameMetadataPatch ToPatch(StoreDetails details)
    {
        var description = details.ShortDescription is { } text
            ? WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]*>", "")).Trim()
            : null;
        var date = details.ReleaseDate is { ComingSoon: false, Date: { } dateText }
            && DateOnly.TryParseExact(dateText, ["MMM d, yyyy", "d MMM, yyyy", "MMMM d, yyyy", "d MMMM, yyyy", "yyyy-MM-dd"],
                CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AllowWhiteSpaces, out var releaseDate)
            ? releaseDate : (DateOnly?)null;
        var screenshots = (details.Screenshots ?? []).Select(shot => ImageUrl(shot?.Full))
            .OfType<string>().Distinct().Take(8).ToArray();
        return new(description, date, new Artwork(null, screenshots.FirstOrDefault() ?? ImageUrl(details.HeaderImage)),
            [], screenshots, Names((details.Genres ?? []).Select(genre => genre?.Description)),
            Names(details.Developers ?? []), Names(details.Publishers ?? []));
    }

    private static string[] Names(IEnumerable<string?> values) => values
        .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string? ImageUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) ? uri.AbsoluteUri : null;

    private sealed record StoreResult(bool? Success, JsonElement Data);
    private sealed record StoreDetails(
        [property: JsonPropertyName("steam_appid")] uint AppId,
        [property: JsonPropertyName("short_description")] string? ShortDescription,
        [property: JsonPropertyName("header_image")] string? HeaderImage,
        [property: JsonPropertyName("release_date")] StoreReleaseDate? ReleaseDate,
        string[]? Developers, string[]? Publishers, StoreGenre?[]? Genres, StoreScreenshot?[]? Screenshots);
    private sealed record StoreReleaseDate([property: JsonPropertyName("coming_soon")] bool ComingSoon, string? Date);
    private sealed record StoreGenre(string? Description);
    private sealed record StoreScreenshot([property: JsonPropertyName("path_full")] string? Full);
}
