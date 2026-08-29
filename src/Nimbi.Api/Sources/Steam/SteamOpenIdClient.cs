using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Nimbi.Api.Sources.Steam;

public sealed class SteamOpenIdState
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _pendingStates = new();
    private readonly ConcurrentDictionary<string, byte> _usedNonces = new();

    public string Issue()
    {
        Prune();
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _pendingStates[state] = DateTimeOffset.UtcNow.AddMinutes(10);
        return state;
    }

    public bool Consume(string state)
    {
        return _pendingStates.TryRemove(state, out var expires) && expires >= DateTimeOffset.UtcNow;
    }

    public bool AcceptNonce(string nonce) => _usedNonces.TryAdd(nonce, 0);

    private void Prune()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (state, expires) in _pendingStates)
        {
            if (expires < now) _pendingStates.TryRemove(state, out _);
        }

        if (_usedNonces.Count > 2048)
        {
            _usedNonces.Clear();
        }
    }
}

public sealed class SteamOpenIdClient(HttpClient http, IOptions<SteamOptions> options, SteamOpenIdState state)
{
    public const string Endpoint = "https://steamcommunity.com/openid/login";

    private static readonly Regex SteamIdPattern = new(
        @"^https?://steamcommunity\.com/openid/id/(\d{17})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex ValidAssertion = new(
        @"^is_valid\s*:\s*true\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    public string CreateLoginUrl()
    {
        var nonce = state.Issue();
        var returnTo = $"{options.Value.CallbackUrl}?state={nonce}";
        var query = QueryString.Create(new Dictionary<string, string?>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.mode"] = "checkid_setup",
            ["openid.return_to"] = returnTo,
            ["openid.realm"] = options.Value.Realm.TrimEnd('/'),
            ["openid.identity"] = "http://specs.openid.net/auth/2.0/identifier_select",
            ["openid.claimed_id"] = "http://specs.openid.net/auth/2.0/identifier_select"
        });

        return Endpoint + query;
    }

    public async Task<string> VerifyAsync(IQueryCollection query, CancellationToken cancellationToken)
    {
        if (!string.Equals(query["openid.mode"], "id_res", StringComparison.Ordinal))
        {
            throw new SteamImportException("Steam sign-in was cancelled or incomplete.", "denied");
        }

        if (!Uri.TryCreate(query["openid.op_endpoint"].ToString(), UriKind.Absolute, out var op)
            || !IsSteamEndpoint(op))
        {
            throw new SteamImportException("Steam sign-in could not be verified.", "failed");
        }

        var claimedId = query["openid.claimed_id"].ToString();
        var match = SteamIdPattern.Match(claimedId);
        if (!match.Success)
        {
            throw new SteamImportException("Steam sign-in could not be verified.", "failed");
        }

        var issuedState = query["state"].ToString();
        if (string.IsNullOrEmpty(issuedState) || !state.Consume(issuedState))
        {
            throw new SteamImportException("Steam sign-in expired. Try connecting again.", "failed");
        }

        if (!ReturnToMatches(query["openid.return_to"].ToString(), options.Value.CallbackUrl, issuedState))
        {
            throw new SteamImportException("Steam sign-in could not be verified.", "failed");
        }

        var responseNonce = query["openid.response_nonce"].ToString();
        if (string.IsNullOrEmpty(responseNonce) || !state.AcceptNonce(responseNonce))
        {
            throw new SteamImportException("Steam sign-in could not be verified.", "failed");
        }

        var form = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in query)
        {
            if (!key.StartsWith("openid.", StringComparison.Ordinal) || value.Count == 0)
            {
                continue;
            }

            form[key] = value.ToString();
        }

        form["openid.mode"] = "check_authentication";

        using var response = await http.PostAsync(
            Endpoint,
            new FormUrlEncodedContent(form),
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode || !ValidAssertion.IsMatch(body))
        {
            throw new SteamImportException("Steam sign-in could not be verified.", "failed");
        }

        return match.Groups[1].Value;
    }

    private static bool IsSteamEndpoint(Uri op)
    {
        if (!op.Host.Equals("steamcommunity.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var path = op.AbsolutePath.TrimEnd('/');
        return path.Equals("/openid/login", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/openid", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReturnToMatches(string returnTo, string callback, string issuedState)
    {
        if (!Uri.TryCreate(returnTo, UriKind.Absolute, out var actual)
            || !Uri.TryCreate(callback, UriKind.Absolute, out var expected))
        {
            return false;
        }

        if (!string.Equals(actual.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actual.Host, expected.Host, StringComparison.OrdinalIgnoreCase)
            || actual.Port != expected.Port
            || !string.Equals(actual.AbsolutePath, expected.AbsolutePath, StringComparison.Ordinal))
        {
            return false;
        }

        var parsed = QueryHelpers.ParseQuery(actual.Query);
        return StringValues.Equals(parsed["state"], issuedState);
    }
}
