using System.Text.Json;

namespace Nimbi.Api.Sources.Nintendo;

internal static class NintendoPortalCards
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEnumerable<Card> Read(string portalJson)
    {
        using var document = JsonDocument.Parse(portalJson);
        var payload = document.RootElement;
        if (!payload.TryGetProperty("cards", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new NintendoImportException("Nintendo did not supply a Virtual Game Cards list.");
        foreach (var entry in entries.EnumerateArray()) yield return ReadCard(entry);
    }

    private static Card ReadCard(JsonElement entry)
    {
        try
        {
            return entry.Deserialize<Card>(Json) ?? new Card(Malformed: true);
        }
        catch (JsonException)
        {
            var title = entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("applicationName", out var name) &&
                name.ValueKind == JsonValueKind.String ? name.GetString() : null;
            return new Card(ApplicationName: title, Malformed: true);
        }
    }

    internal sealed record Card(
        string? ApplicationId = null, string? ApplicationName = null,
        string? Publisher = null, string? ApparentPlatform = null,
        bool? Owned = null, bool? ContainsReleased = null,
        bool? HasReleasedApplication = null, bool? HasReleasedAddOnContents = null, bool? HasReleasedUpgrade = null,
        bool? HasReleasedNxApplication = null, bool? HasReleasedOunceApplication = null, bool Malformed = false);
}

public sealed class NintendoImportException(string message) : Exception(message);
