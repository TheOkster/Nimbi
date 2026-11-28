using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Epic;
using Nimbi.Api.Sources.Ea;
using Nimbi.Api.Sources.Ubisoft;
using Nimbi.Api.Sources.Gog;
using Nimbi.Api.Sources.PlayStation;
using Nimbi.Api.Sources.Steam;
using Nimbi.Api.Sources.Humble;
using Nimbi.Api.Sources.Xbox;

namespace Nimbi.Api;

internal static class ProviderCapabilitiesEndpoints
{
    private sealed record ProviderCapability(
        string Id, string Label, bool Installed = false,
        bool SignIn = false, bool LibrarySync = false, bool AchievementSync = false,
        string? SignInPath = null, bool MetadataEnrichment = false,
        ArtworkCredentialStatus? Artwork = null, string? AccountFlow = null);

    public static void MapProviderCapabilities(this WebApplication app, bool desktopClient)
    {
        app.MapGet("/api/providers", async (SteamConnectionService steam, ProviderCredentials artwork, CancellationToken cancellationToken) =>
        {
            var status = await steam.GetStatusAsync(cancellationToken);
            var igdb = artwork.Status("igdb");
            ProviderCapability[] providers =
            [
                new("steam", "Steam", true, true, status.ImportConfigured, false, "/api/sources/steam/connect", MetadataEnrichment: true),
                new("playstation", "PlayStation Network", Installed: true, SignIn: true, LibrarySync: true, AchievementSync: true,
                    SignInPath: PlayStationSignIn.AccountPage, AccountFlow: "standard"),
                new("xbox", "Xbox", Installed: true, SignIn: true, LibrarySync: true,
                    SignInPath: XboxSignIn.Url, AccountFlow: "standard"),
                new("battlenet", "Battle.net", Installed: desktopClient, SignIn: desktopClient, LibrarySync: desktopClient, SignInPath: "https://account.battle.net/overview", AccountFlow: "standard"),
                new("amazon", "Amazon Games", Installed: desktopClient, SignIn: desktopClient,
                    LibrarySync: desktopClient, SignInPath: "https://www.amazon.com/", AccountFlow: "standard"),
                new("epic", "Epic Games", Installed: true, SignIn: true, LibrarySync: true, AchievementSync: true,
                    SignInPath: EpicSignIn.Url, AccountFlow: "standard"),
                new("gog", "GOG", Installed: true, SignIn: true, LibrarySync: true, AchievementSync: true,
                    SignInPath: GogSignIn.Url, AccountFlow: "standard"),
                new("nintendo", "Nintendo",
                    Installed: desktopClient, SignIn: desktopClient, LibrarySync: desktopClient, AccountFlow: "nintendo"),
                new("ubisoft", "Ubisoft Connect", Installed: true, SignIn: true, LibrarySync: true, AchievementSync: true,
                    SignInPath: UbisoftSignIn.Url, AccountFlow: "standard"),
                new("ea", "EA app", Installed: true, SignIn: true, LibrarySync: true, AchievementSync: true, SignInPath: EaClient.SignInUrl, AccountFlow: "standard"),
                new("humble", "Humble Bundle", Installed: desktopClient, SignIn: desktopClient,
                    LibrarySync: desktopClient, SignInPath: HumbleSignIn.LibraryUrl, AccountFlow: "standard"),
                new("igdb", "IGDB", Installed: true, MetadataEnrichment: igdb.Configured, Artwork: igdb),
                new("steamgriddb", "SteamGridDB", Installed: true, Artwork: artwork.Status("steamgriddb"))
            ];
            return Results.Ok(providers);
        });
    }
}
