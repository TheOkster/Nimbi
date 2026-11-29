using System.Text.RegularExpressions;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Igdb;

internal sealed partial class IgdbEnricher
{
    private const double MinimumXboxTitleSimilarity = 0.89;
    private const double XboxMatchMargin = 7;

    private static readonly HashSet<string> EditionWords = new(StringComparer.Ordinal)
    {
        "demo", "trial", "beta", "preview", "apex", "remake", "remaster", "remastered",
        "deluxe", "definitive", "ultimate", "complete", "collection", "bundle", "edition", "hd",
        "expansion", "dlc", "goty"
    };

    private static readonly string[] RomanSequels =
        ["II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI"];

    private static string XboxSearchTitle(string title) => XboxPlatformSuffix().Replace(
        title.Replace("™", "").Replace("®", "").Replace("©", ""), "").Trim();

    private static IgdbGame? MatchXboxTitle(Game game, IEnumerable<IgdbGame> results)
        => MatchFuzzyTitle(game, results, true);

    private static IgdbGame? MatchFuzzyTitle(Game game, IEnumerable<IgdbGame> results, bool xbox)
    {
        var title = XboxTitle.Parse(game.Title);
        var developers = game.Developers.Select(Normalize).Where(name => name.Length > 0).ToHashSet(StringComparer.Ordinal);
        var platforms = xbox ? XboxMatchPlatforms(game) : game.Copies.SelectMany(copy => copy.GetPlatformIds())
            .SelectMany(PlatformNames).ToHashSet(StringComparer.Ordinal);
        var candidates = new List<(IgdbGame Game, double Score, bool HasEvidence)>();

        foreach (var result in results.Where(result => result.Id > 0).DistinctBy(result => result.Id))
        {
            var platform = result.Platforms?.Any(candidate => platforms.Contains(Normalize(candidate.Name))) == true;
            if (platforms.Count > 0 && !platform) continue;

            var canonical = XboxTitle.Parse(result.Name);
            if (!title.Edition.SetEquals(canonical.Edition)) continue;
            if (title.Numbers.Length > 0 && canonical.Numbers.Length > 0 &&
                !title.Numbers.SequenceEqual(canonical.Numbers)) continue;

            var similarity = (result.AlternativeNames ?? []).Select(alias => XboxTitle.Parse(alias.Name))
                .Prepend(canonical).Max(candidate => title.Similarity(candidate));
            if (similarity < MinimumXboxTitleSimilarity) continue;

            var developer = result.InvolvedCompanies?.Any(company => company.Developer &&
                developers.Contains(Normalize(company.Company?.Name))) == true;
            var year = game.ReleaseDate is { } release &&
                (ReleaseDate(result.FirstReleaseDate)?.Year == release.Year ||
                 result.ReleaseDates?.Any(date => ReleaseDate(date.Date)?.Year == release.Year) == true);
            // The platform can support an exact title. A fuzzy title needs a stronger signal.
            var hasEvidence = developer || year || (similarity == 1 && platform);
            var score = similarity * 100 + (developer ? 12 : 0) + (year ? 8 : 0) + (platform ? 4 : 0);
            candidates.Add((result, score, hasEvidence));
        }

        var best = candidates.OrderByDescending(candidate => candidate.Score).Take(2).ToArray();
        return best.Length > 0 && best[0].HasEvidence &&
            (best.Length == 1 || best[0].Score - best[1].Score >= XboxMatchMargin) ? best[0].Game : null;
    }

    private static HashSet<string> XboxMatchPlatforms(Game game)
    {
        var reported = game.Copies.Where(copy => copy.SourceId == "xbox").SelectMany(copy => copy.GetPlatformIds())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var oldest = Sources.Xbox.XboxPlatforms.ConsoleGenerations.FirstOrDefault(reported.Contains);
        var platforms = oldest is null ? new HashSet<string>(StringComparer.Ordinal) :
            PlatformNames(oldest).ToHashSet(StringComparer.Ordinal);
        if (reported.Contains("pc")) platforms.UnionWith(PlatformNames("pc"));
        return platforms;
    }

    private static string[] XboxReleasePlatformIds(IgdbGame game)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var releases = (game.ReleaseDates ?? [])
            .Where(release => ReleaseDate(release.Date) is { } date && date <= today)
            .Select(release => Normalize(release.Platform?.Name)).ToHashSet(StringComparer.Ordinal);
        return Sources.Xbox.XboxPlatforms.ConsoleGenerations
            .Where(platform => PlatformNames(platform).Any(releases.Contains)).ToArray();
    }

    private sealed record XboxTitle(string Text, string[] Numbers, HashSet<string> Edition)
    {
        public static XboxTitle Parse(string title)
        {
            var words = TitleWords().Matches(XboxSearchTitle(title)).Select(match => match.Value)
                .Select((word, index) =>
                {
                    // A title's first word can be a roman-looking word, such as "Mix".
                    var roman = index > 0 ? Array.IndexOf(RomanSequels, word) : -1;
                    return roman >= 0 ? (roman + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) : Normalize(word);
                }).ToArray();
            return new(string.Concat(words), words.Where(word => word.Length > 0 && word.All(char.IsAsciiDigit)).ToArray(),
                words.Where(EditionWords.Contains).ToHashSet(StringComparer.Ordinal));
        }

        public double Similarity(XboxTitle other)
        {
            if (!Numbers.SequenceEqual(other.Numbers) || (other.Edition.Count > 0 && !Edition.SetEquals(other.Edition)))
                return 0;
            if (Text.Length > 0 && Text == other.Text) return 1;
            var length = Math.Max(Text.Length, other.Text.Length);
            if (Math.Min(Text.Length, other.Text.Length) < 8 || Math.Abs(Text.Length - other.Text.Length) > length * (1 - MinimumXboxTitleSimilarity))
                return 0;
            return 1 - (double)EditDistance(Text, other.Text) / length;
        }
    }

    internal static double ArtworkTitleSimilarity(string left, string right)
    {
        var a = XboxTitle.Parse(left);
        var b = XboxTitle.Parse(right);
        return a.Edition.SetEquals(b.Edition) ? a.Similarity(b) : 0;
    }

    private static int EditDistance(string left, string right)
    {
        var row = Enumerable.Range(0, right.Length + 1).ToArray();
        for (var i = 0; i < left.Length; i++)
        {
            var diagonal = row[0]++;
            for (var j = 0; j < right.Length; j++)
            {
                var above = row[j + 1];
                row[j + 1] = Math.Min(Math.Min(above, row[j]) + 1, diagonal + (left[i] == right[j] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[^1];
    }

    [GeneratedRegex(@"\s*\((?:Xbox(?: One| Series(?: X\|S)?)?|Windows(?: 10| 11)?|PC)\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex XboxPlatformSuffix();

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex TitleWords();
}
