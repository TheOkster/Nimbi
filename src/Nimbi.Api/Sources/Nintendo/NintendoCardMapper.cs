using System.Text.RegularExpressions;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Nintendo;

internal static class NintendoCardMapper
{
    private const string Switch = "nintendo-switch";
    private const string Switch2 = "nintendo-switch-2";
    private static readonly Regex EditionMarker = new(
        @"\s*(?:[-–—:：([（［]\s*)?(?<![\p{L}\p{N}])Nintendo\s+Switch\s*2\s+Edition\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UpgradePackSuffix = new(
        @"\s*(?:[-–—:：]\s*)?\b(?:Nintendo\s+Switch\s*2\s+)?Upgrade Pack\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static NintendoCardMapping Map(IEnumerable<NintendoPortalCards.Card> cards, DateTimeOffset addedAt, CancellationToken ct)
    {
        var issues = new List<NintendoImportIssue>();
        var borrowed = 0;
        var titles = new Dictionary<string, ImportedTitle>(StringComparer.OrdinalIgnoreCase);
        var content = new Dictionary<string, NintendoContent>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in cards)
        {
            ct.ThrowIfCancellationRequested();
            var title = card.ApplicationName?.Trim();
            var label = string.IsNullOrEmpty(title) ? "Unnamed Nintendo card" : title;
            if (card.Malformed)
            {
                issues.Add(new(label, "Nintendo returned unexpected data for this card."));
                continue;
            }
            if (card.Owned is null)
            {
                issues.Add(new(label, "Nintendo did not confirm ownership."));
                continue;
            }
            if (card.Owned == false)
            {
                borrowed++;
                continue;
            }

            var externalId = card.ApplicationId?.Trim();
            if (string.IsNullOrEmpty(externalId))
            {
                issues.Add(new(label, "Nintendo did not supply an application ID."));
                continue;
            }

            var download = card.HasReleasedAddOnContents == true;
            var upgrade = card.HasReleasedUpgrade == true;
            if (card.ContainsReleased == false ||
                (card.HasReleasedApplication != true && !(download || upgrade)))
            {
                issues.Add(new(label, card.ContainsReleased == false
                    ? "The card has no released content."
                    : "Nintendo did not identify a released game, DLC, or upgrade."));
                continue;
            }

            var hasBaseGame = card.HasReleasedApplication == true;
            var platform = Platform(card);
            var publisher = card.Publisher?.Trim();
            var (originalTitle, editionTitle) = SplitTitle(title);
            if (upgrade && editionTitle is null && originalTitle is not null)
            {
                originalTitle = UpgradePackSuffix.Replace(originalTitle, "");
                if (originalTitle.Length == 0) originalTitle = null;
            }
            var hasEdition = upgrade || (hasBaseGame && editionTitle is not null &&
                (platform == Switch2 || card.HasReleasedOunceApplication == true));
            var hasDigitalOriginal = hasBaseGame && (!hasEdition || card.HasReleasedNxApplication == true ||
                (card.HasReleasedNxApplication is null && platform == Switch));

            if (download || upgrade || hasEdition)
            {
                var previous = content.GetValueOrDefault(externalId);
                var basePlatform = hasEdition ? Switch : platform;
                // A Switch 2 Edition entitlement doesn't tell us how the original Switch game was acquired.
                var inferredBase = !hasDigitalOriginal && basePlatform is not null && originalTitle is not null
                    ? BuildTitle(originalTitle, publisher, basePlatform, externalId, addedAt, hasEdition ? null : CopyFormat.Physical)
                    : null;
                if (previous?.InferredBase is { } previousBase && (!hasEdition || inferredBase is null))
                    inferredBase = previousBase;

                editionTitle ??= previous?.Edition?.Title;
                if (hasEdition && editionTitle is null && originalTitle is not null)
                    editionTitle = $"{originalTitle} – Nintendo Switch 2 Edition";
                var edition = hasEdition && editionTitle is not null
                    ? BuildTitle(editionTitle, publisher, Switch2, externalId, addedAt, CopyFormat.Digital)
                    : previous?.Edition;
                content[externalId] = new(label, download || previous?.HasDlc == true, upgrade || previous?.HasUpgrade == true,
                    inferredBase, edition);
            }

            if (!hasDigitalOriginal) continue;
            var originalPlatform = hasEdition ? Switch : platform;
            if (originalPlatform is null || originalTitle is null)
            {
                issues.Add(new(label, "Nintendo did not identify the base game's name or platform."));
                continue;
            }

            titles.TryAdd(externalId, BuildTitle(originalTitle, publisher, originalPlatform, externalId, addedAt, CopyFormat.Digital));
        }

        return new(titles, content, issues, borrowed);
    }

    internal static (string? Original, string? Edition) SplitTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return (null, null);
        var clean = title.Replace("™", "").Replace("®", "").Trim();
        var marker = EditionMarker.Match(clean);
        if (!marker.Success) return (clean, null);
        var original = clean[..marker.Index].TrimEnd();
        return (original.Length == 0 ? null : original, UpgradePackSuffix.Replace(clean, ""));
    }

    private static ImportedTitle BuildTitle(string title, string? publisher, string platform, string externalId,
        DateTimeOffset addedAt, CopyFormat? format) =>
        new(title, [], string.IsNullOrEmpty(publisher) ? [] : [publisher], [], null, Artwork.None,
            new ImportedCopy(platform, format switch
                {
                    CopyFormat.Physical => "nintendo-retail",
                    CopyFormat.Digital => "nintendo-eshop",
                    _ => "unknown-storefront"
                },
                format, 0, null, addedAt, externalId, null, null, null, HasPlaytime: false));

    private static string? Platform(NintendoPortalCards.Card card)
    {
        if (card.HasReleasedNxApplication == true && card.HasReleasedOunceApplication != true)
            return Switch;
        if (card.HasReleasedOunceApplication == true && card.HasReleasedNxApplication != true)
            return Switch2;
        return card.ApparentPlatform switch
        {
            "NX" => Switch,
            "OUNCE" => Switch2,
            _ => null
        };
    }
}

internal sealed record NintendoContent(string Title, bool HasDlc, bool HasUpgrade, ImportedTitle? InferredBase,
    ImportedTitle? Edition);
internal sealed record NintendoCardMapping(IReadOnlyDictionary<string, ImportedTitle> Titles,
    IReadOnlyDictionary<string, NintendoContent> Content, IReadOnlyList<NintendoImportIssue> Issues, int Borrowed);
