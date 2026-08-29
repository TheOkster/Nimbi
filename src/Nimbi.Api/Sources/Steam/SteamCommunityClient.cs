using System.Xml;
using System.Xml.Linq;

namespace Nimbi.Api.Sources.Steam;

public sealed record SteamPublicProfile(
    string SteamId64,
    string PersonaName,
    string? AvatarUrl,
    string PrivacyState);

public sealed class SteamCommunityClient(HttpClient http)
{
    public async Task<SteamPublicProfile> GetProfileAsync(string steamId64, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"/profiles/{Uri.EscapeDataString(steamId64)}/?xml=1", cancellationToken);
        response.EnsureSuccessStatusCode();
        var xml = await ReadXmlAsync(response, cancellationToken);
        if (xml.Root is null || xml.Root.Name != "profile")
        {
            throw new SteamImportException("Steam profile could not be loaded.", "failed");
        }

        var id = xml.Root.Element("steamID64")?.Value;
        if (!string.Equals(id, steamId64, StringComparison.Ordinal))
        {
            throw new SteamImportException("Steam profile could not be loaded.", "failed");
        }

        var name = xml.Root.Element("steamID")?.Value?.Trim();
        var avatar = xml.Root.Element("avatarFull")?.Value?.Trim();
        var privacy = xml.Root.Element("privacyState")?.Value?.Trim() ?? "unknown";
        return new SteamPublicProfile(
            steamId64,
            string.IsNullOrEmpty(name) ? steamId64 : name,
            string.IsNullOrEmpty(avatar) ? null : avatar,
            privacy);
    }

    private static async Task<XDocument> ReadXmlAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true
        };

        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader);
    }
}
