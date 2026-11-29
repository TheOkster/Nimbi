using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Nimbi.Api.Sources.Igdb;

public sealed class IgdbOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public bool Configured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

internal sealed class IgdbException(string message, int status, int? providerStatus = null) : Exception(message)
{
    public int Status { get; } = status;
    public int? ProviderStatus { get; } = providerStatus;
}

internal sealed class IgdbClient(IHttpClientFactory clients, ProviderCredentials credentials)
{
    private readonly SemaphoreSlim _gate = new(1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };
    private Token? _token;
    private ProviderCredential? _tokenCredential;
    private DateTimeOffset _tokenExpires;
    private long? _lastRequest;

    public const string GameFields = "id,name,summary,first_release_date,total_rating,genres.name,platforms.name,"
        + "cover.image_id,artworks.image_id,screenshots.image_id,involved_companies.company.name,"
        + "involved_companies.developer,involved_companies.publisher";
    public const string MatchingGameFields = GameFields + ",alternative_names.name," + XboxReleaseFields;
    public const string XboxGameFields = MatchingGameFields;
    public const string XboxReleaseFields = "release_dates.date,release_dates.platform.name";

    public async Task<T> QueryAsync<T>(string path, string query, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var credential = credentials.Get("igdb")
                ?? throw new IgdbException("Set up IGDB in Settings to use it.", 503);

            // Serialize requests and stay below IGDB's four-request-per-second limit.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var token = await GetTokenAsync(credential, cancellationToken);
                if (_lastRequest is { } last)
                {
                    var wait = TimeSpan.FromMilliseconds(300) - System.Diagnostics.Stopwatch.GetElapsedTime(last);
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
                }
                using var request = new HttpRequestMessage(HttpMethod.Post, path)
                {
                    Content = new StringContent(query, Encoding.UTF8, "text/plain")
                };
                request.Headers.Add("Client-ID", credential.ClientId!);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var client = clients.CreateClient("Igdb");
                _lastRequest = System.Diagnostics.Stopwatch.GetTimestamp();
                using var response = await client.SendAsync(request, cancellationToken);
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    _token = null;
                    continue;
                }
                if (!response.IsSuccessStatusCode) throw Error(response.StatusCode);
                return await ReadAsync<T>(response, cancellationToken);
            }
            throw Error(HttpStatusCode.Unauthorized);
        }
        catch (HttpRequestException)
        {
            throw new IgdbException("Nimbi could not reach Twitch or IGDB. Try again shortly.", 502);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IgdbException("Twitch or IGDB took too long to respond. Try again shortly.", 504);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> GetTokenAsync(ProviderCredential credential, CancellationToken cancellationToken)
    {
        if (_token is not null && _tokenCredential == credential && _tokenExpires > DateTimeOffset.UtcNow)
            return _token.AccessToken;

        using var client = clients.CreateClient("Twitch");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = credential.ClientId!,
            ["client_secret"] = credential.Secret,
            ["grant_type"] = "client_credentials"
        });
        using var response = await client.PostAsync("oauth2/token", form, cancellationToken);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IgdbException("Twitch rejected the configured IGDB credentials. Check the client ID and secret.",
                502, (int)response.StatusCode);
        if (!response.IsSuccessStatusCode) throw Error(response.StatusCode);

        var token = await ReadAsync<Token>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(token.AccessToken) || token.ExpiresIn <= 0)
            throw new IgdbException("Twitch did not return a usable app token.", 502);
        _token = token;
        _tokenCredential = credential;
        _tokenExpires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, token.ExpiresIn - 60));
        return token.AccessToken;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new IgdbException("Twitch or IGDB returned an unexpected response.", 502, (int)response.StatusCode);
        }
    }

    private static IgdbException Error(HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests => new("IGDB is rate limiting requests. Try again shortly.", 429, (int)status),
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new("IGDB refused the request. Check the configured Twitch credentials.", 502, (int)status),
        _ => new("Twitch or IGDB could not complete the request. Try again shortly.", 502, (int)status)
    };

    private sealed record Token(string AccessToken, int ExpiresIn);
}
