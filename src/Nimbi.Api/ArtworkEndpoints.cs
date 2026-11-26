using System.Net;
using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api;

internal static class ArtworkEndpoints
{
    private const int MaxImageBytes = 10 * 1024 * 1024;
    private sealed record CredentialRequest(string? ClientId, string? Secret);
    private sealed record Selection(string? Provider, string? Url);

    public static void MapArtwork(this WebApplication app)
    {
        var settings = app.MapGroup("/api/artwork").AddEndpointFilter(OnlyLocal);
        settings.MapPut("/credentials/{provider}", (string provider, CredentialRequest input, ProviderCredentials credentials,
            IgdbAutoEnrichment automatic) =>
        {
            if (!ProviderCredentials.SupportsArtwork(provider)) return Results.NotFound();
            var id = input.ClientId?.Trim();
            var secret = input.Secret?.Trim();
            if (!IsToken(secret) || (provider == "igdb" && !IsToken(id)))
                return Results.BadRequest(new { error = provider == "igdb"
                    ? "Enter a valid Twitch client ID and client secret." : "Enter a valid SteamGridDB API key." });
            credentials.Set(provider, new(provider == "igdb" ? id : null, secret!));
            if (provider == "igdb") automatic.Request();
            return Results.NoContent();
        });
        settings.MapDelete("/credentials/{provider}", (string provider, ProviderCredentials credentials) =>
        {
            if (!ProviderCredentials.SupportsArtwork(provider)) return Results.NotFound();
            credentials.Set(provider, null);
            return Results.NoContent();
        });
        settings.MapGet("/preferences", (SqliteArtworkStore artwork) => Results.Ok(artwork.GetPreferences()));
        settings.MapPut("/preferences", (ArtworkPreferences preferences, SqliteArtworkStore artwork) =>
        {
            if (!ProviderCredentials.SupportsArtwork(preferences.Cover) || !ProviderCredentials.SupportsArtwork(preferences.Background))
                return Results.BadRequest(new { error = "Choose IGDB or SteamGridDB for each artwork type." });
            artwork.SavePreferences(preferences);
            return Results.NoContent();
        });

        var games = app.MapGroup("/api/games/{id:guid}/artwork/{slot}").AddEndpointFilter(OnlyLocal);
        games.MapGet("/options", async (Guid id, string slot, string provider, IGameRepository library,
            IgdbEnricher igdb, SteamGridDbClient steamGridDb, CancellationToken cancellationToken) =>
        {
            if (!IsSlot(slot) || !ProviderCredentials.SupportsArtwork(provider)) return Results.NotFound();
            var game = await library.GetAsync(id, cancellationToken);
            if (game is null) return Results.NotFound();
            var candidates = provider == "igdb"
                ? await igdb.FindArtworkAsync(game, slot, cancellationToken)
                : await steamGridDb.FindArtworkAsync(game, slot, cancellationToken);
            return Results.Ok(candidates);
        });
        games.MapPut("", (Guid id, string slot, Selection selection, SqliteArtworkStore artwork) =>
        {
            if (!IsSlot(slot)) return Results.NotFound();
            if (selection.Provider is null || !ArtworkUrls.IsAllowed(selection.Provider, selection.Url))
                return Results.BadRequest(new { error = "Select an image from IGDB or SteamGridDB." });
            return artwork.Save(id, slot, selection.Url, null) ? Results.NoContent() : Results.NotFound();
        });
        games.MapPut("/upload", async (Guid id, string slot, HttpRequest request, SqliteArtworkStore artwork,
            CancellationToken cancellationToken) =>
        {
            if (!IsSlot(slot)) return Results.NotFound();
            if (request.ContentLength > MaxImageBytes) return ImageTooLarge();
            using var buffer = new MemoryStream();
            var chunk = new byte[64 * 1024];
            int count;
            while ((count = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + count > MaxImageBytes) return ImageTooLarge();
                buffer.Write(chunk, 0, count);
            }

            var bytes = buffer.ToArray();
            var type = DetectImageType(bytes);
            if (type is null)
                return Results.BadRequest(new { error = "Choose a JPEG, PNG, or WebP image." });
            return artwork.Save(id, slot, null, new(bytes, type)) ? Results.NoContent() : Results.NotFound();
        });
        games.MapGet("/image", (Guid id, string slot, string? v, HttpContext context, SqliteArtworkStore artwork) =>
        {
            if (!IsSlot(slot) || !Guid.TryParseExact(v, "N", out _)) return Results.NotFound();
            var image = artwork.GetImage(id, slot, v);
            if (image is null) return Results.NotFound();
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(image.Bytes, image.ContentType);
        });
        games.MapDelete("", async (Guid id, string slot, IGameRepository library, SqliteArtworkStore artwork,
            CancellationToken cancellationToken) =>
        {
            if (!IsSlot(slot) || await library.GetAsync(id, cancellationToken) is null) return Results.NotFound();
            artwork.Delete(id, slot);
            return Results.NoContent();
        });
    }

    private static async ValueTask<object?> OnlyLocal(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        if (!IsLocal(invocation.HttpContext)) return LocalOnly();
        try { return await next(invocation); }
        catch (ArtworkException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
        catch (IgdbException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
    }

    internal static bool IsLocal(HttpContext context)
    {
        var request = context.Request;
        var address = context.Connection.RemoteIpAddress;
        var host = request.Host.Host.Trim('[', ']');
        if (address is null || !IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address) ||
            !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip))) ||
            request.Headers["Sec-Fetch-Site"] == "cross-site")
            return false;

        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0 || origin.Equals($"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase) ||
            origin is "http://localhost:5173" or "http://127.0.0.1:5173" or "http://[::1]:5173";
    }

    private static IResult LocalOnly() => Results.Json(new { error = "Artwork settings and images are available on this device." }, statusCode: 403);
    private static IResult ImageTooLarge() => Results.Json(new { error = "Choose an image no larger than 10 MB." }, statusCode: 413);
    private static bool IsSlot(string slot) => slot is "cover" or "background";
    private static bool IsToken(string? value) =>
        value is { Length: > 0 and <= 256 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string? DetectImageType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return "image/jpeg";
        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8)) return "image/webp";
        return null;
    }
}
