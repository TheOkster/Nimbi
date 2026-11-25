using Nimbi.Api.Sources.Steam;

namespace Nimbi.Api;

internal static class ProviderCapabilitiesEndpoints
{
    private sealed record ProviderCapability(
        string Id, string Label, bool Installed = false,
        bool SignIn = false, bool LibrarySync = false, bool AchievementSync = false,
        string? SignInPath = null);

    public static void MapProviderCapabilities(this WebApplication app)
    {
        app.MapGet("/api/providers", async (SteamConnectionService steam, CancellationToken cancellationToken) =>
        {
            var status = await steam.GetStatusAsync(cancellationToken);
            ProviderCapability[] providers =
            [
                new("steam", "Steam", true, true, status.ImportConfigured, false, "/api/sources/steam/connect"),
                new("playstation", "PlayStation Network"),
                new("xbox", "Xbox"),
                new("epic", "Epic Games"),
                new("gog", "GOG"),
                new("nintendo", "Nintendo"),
                new("ubisoft", "Ubisoft Connect"),
                new("ea", "EA app"),
                new("igdb", "IGDB")
            ];
            return Results.Ok(providers);
        });
    }
}
