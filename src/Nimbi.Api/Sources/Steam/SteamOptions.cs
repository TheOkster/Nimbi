namespace Nimbi.Api.Sources.Steam;

public sealed class SteamOptions
{
    public const string SectionName = "Steam";

    /// <summary>
    /// Operator-owned Steam Web API key. Never sent to the browser.
    /// Set with Steam__WebApiKey or <c>dotnet user-secrets set "Steam:WebApiKey"</c>.
    /// </summary>
    public string? WebApiKey { get; set; }

    /// <summary>Public origin of this API, used as the OpenID realm.</summary>
    public string Realm { get; set; } = "http://localhost:5080";

    /// <summary>Frontend origin to return to after Steam sign-in.</summary>
    public string ClientOrigin { get; set; } = "http://localhost:5173";
    public bool DesktopClient { get; set; }

    public string CallbackPath { get; set; } = "/api/sources/steam/callback";

    public string CallbackUrl => $"{Realm.TrimEnd('/')}{CallbackPath}";
}
