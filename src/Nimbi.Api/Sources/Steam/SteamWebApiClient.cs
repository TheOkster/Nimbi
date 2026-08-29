using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Nimbi.Api.Sources.Steam;

public sealed class SteamWebApiClient(HttpClient http, IOptions<SteamOptions> options, ILogger<SteamWebApiClient> log)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.WebApiKey);

    public async Task<SteamOwnedLibrary> GetOwnedGamesAsync(
        string steamId64,
        CancellationToken cancellationToken)
    {
        var key = options.Value.WebApiKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            throw new SteamImportException(
                "Steam import is not configured on this server.",
                "unconfigured");
        }

        var url =
            $"/IPlayerService/GetOwnedGames/v1/?steamid={Uri.EscapeDataString(steamId64)}"
            + "&include_appinfo=1&include_played_free_games=1"
            + $"&key={Uri.EscapeDataString(key)}";

        using var response = await http.GetAsync(url, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            log.LogError("Steam Web API rejected the configured operator key.");
            throw new SteamImportException("Steam import is not available.", "unconfigured");
        }

        if (!response.IsSuccessStatusCode)
        {
            log.LogWarning("Steam Web API returned {StatusCode}", (int)response.StatusCode);
            throw new SteamImportException("Steam library could not be loaded.", "failed");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var parsed = await JsonSerializer.DeserializeAsync<SteamOwnedGamesEnvelope>(stream, JsonOptions, cancellationToken);
        var body = parsed?.Response;
        if (body?.GameCount is null)
        {
            return SteamOwnedLibrary.Hidden;
        }

        return new SteamOwnedLibrary(true, body.Games ?? []);
    }
}

public sealed record SteamOwnedLibrary(bool GameListVisible, IReadOnlyList<SteamOwnedGame> Games)
{
    public static SteamOwnedLibrary Hidden { get; } = new(false, []);
}

public sealed record SteamOwnedGamesEnvelope(
    [property: JsonPropertyName("response")] SteamOwnedGamesResponse? Response);

public sealed record SteamOwnedGamesResponse(
    [property: JsonPropertyName("game_count")] int? GameCount,
    [property: JsonPropertyName("games")] IReadOnlyList<SteamOwnedGame>? Games);

public sealed record SteamOwnedGame(
    [property: JsonPropertyName("appid")] int AppId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("playtime_forever")] int PlaytimeForever,
    [property: JsonPropertyName("rtime_last_played")] long? RtimeLastPlayed);
