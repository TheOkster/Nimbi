using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Xbox;

internal static class XboxPlatforms
{
    internal static readonly IReadOnlyList<string> ConsoleGenerations = ["xbox-360", "xbox-one", "xbox-series"];

    internal static bool HasMultipleGenerations(GameCopy copy) =>
        copy.SourceId == "xbox" && !copy.HasUserPlatforms &&
        copy.GetPlatformIds().Count(IsConsoleGeneration) > 1;

    internal static IReadOnlyList<string> GetReportedPlatformIds(GameCopy copy)
    {
        if (copy.SourceId != "xbox") return [copy.PlatformId];
        var reported = copy.ReadPlatformIds(GameCopy.SupportedPlatformIdsKey);
        // Xbox lists Series compatibility for the Xbox One release of Forza Motorsport 6.
        if (copy.ExternalId == "1694054782")
            return reported?.Contains("pc", StringComparer.OrdinalIgnoreCase) == true
                ? ["xbox-one", "pc"] : ["xbox-one"];
        return reported is null ? [copy.PlatformId] : reported.Length > 0 ? reported : ["xbox"];
    }

    internal static IReadOnlyList<string> GetReleasePlatformIds(GameCopy copy, IReadOnlyList<string>? releasePlatforms)
    {
        var platforms = copy.GetPlatformIds();
        if (copy.SourceId != "xbox" || copy.HasUserPlatforms) return platforms;

        var consoles = ConsoleGenerations.Where(id => platforms.Contains(id, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (consoles.Length <= 1) return platforms;
        var releases = consoles.Where(id => releasePlatforms?.Contains(id, StringComparer.OrdinalIgnoreCase) == true).ToArray();
        return platforms.Where(id => !IsConsoleGeneration(id))
            .Concat(releases.Length > 0 ? releases : [consoles[0]]).ToArray();
    }

    private static bool IsConsoleGeneration(string id) => ConsoleGenerations.Contains(id, StringComparer.OrdinalIgnoreCase);
}
