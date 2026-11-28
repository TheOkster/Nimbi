using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Nimbi.Api.Sources.Amazon;

public sealed record AmazonSignInRequest(string Url, string Verifier, string Serial, string ClientId);

public static class AmazonSignIn
{
    private const string DeviceType = "A2UMVHOX7UP4V7";

    public static AmazonSignInRequest Create()
    {
        var verifier = Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlTextEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var serial = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var clientId = Convert.ToHexString(Encoding.ASCII.GetBytes($"{serial}#{DeviceType}")).ToLowerInvariant();
        var url = QueryHelpers.AddQueryString("https://www.amazon.com/ap/signin", new Dictionary<string, string?>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.claimed_id"] = "http://specs.openid.net/auth/2.0/identifier_select",
            ["openid.identity"] = "http://specs.openid.net/auth/2.0/identifier_select",
            ["openid.mode"] = "checkid_setup", ["openid.oa2.scope"] = "device_auth_access",
            ["openid.ns.oa2"] = "http://www.amazon.com/ap/ext/oauth/2",
            ["openid.oa2.response_type"] = "code", ["openid.oa2.code_challenge_method"] = "S256",
            ["openid.oa2.client_id"] = "device:" + clientId, ["language"] = "en_US",
            ["marketPlaceId"] = "ATVPDKIKX0DER", ["openid.return_to"] = "https://www.amazon.com",
            ["openid.pape.max_auth_age"] = "0", ["openid.assoc_handle"] = "amzn_sonic_games_launcher",
            ["pageId"] = "amzn_sonic_games_launcher", ["openid.oa2.code_challenge"] = challenge
        });
        return new(url, verifier, serial, clientId);
    }
}
