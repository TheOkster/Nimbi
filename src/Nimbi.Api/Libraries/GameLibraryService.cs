using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public interface IGameLibraryService
{
    Task<LibraryResponse> QueryAsync(LibraryQuery query, CancellationToken cancellationToken);
    Task<GameDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class GameLibraryService(
    IGameRepository games,
    ILibraryCatalog catalog,
    IAchievementStore achievements) : IGameLibraryService
{
    public async Task<LibraryResponse> QueryAsync(LibraryQuery query, CancellationToken cancellationToken)
    {
        var library = await games.ListAsync(cancellationToken);
        var filtered = library.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            filtered = filtered.Where(game => MatchesSearch(game, term));
        }

        if (query.PlatformIds.Count > 0)
        {
            filtered = filtered.Where(game =>
                game.Copies.Any(copy => copy.GetReleasePlatformIds(game.Metadata?.IgdbXboxReleasePlatforms)
                    .Intersect(query.PlatformIds, StringComparer.OrdinalIgnoreCase).Any()));
        }

        if (query.SourceIds.Count > 0)
        {
            filtered = filtered.Where(game =>
                game.Copies.Any(copy => query.SourceIds.Contains(copy.SourceId, StringComparer.OrdinalIgnoreCase)));
        }

        if (query.Formats.Count > 0)
        {
            filtered = filtered.Where(game => game.Copies.Any(copy => MatchesFormat(copy, query.Formats)));
        }

        if (query.StatusIds.Count > 0)
        {
            filtered = filtered.Where(game =>
                query.StatusIds.Contains(game.User.StatusId, StringComparer.OrdinalIgnoreCase));
        }

        filtered = query.Sort switch
        {
            LibrarySort.Title => filtered.OrderBy(game => game.SortTitle ?? game.Title, StringComparer.OrdinalIgnoreCase).ThenBy(game => game.Title, StringComparer.OrdinalIgnoreCase),
            LibrarySort.Playtime => filtered.OrderByDescending(game => game.PlaytimeSeconds),
            LibrarySort.LastPlayed => filtered.OrderByDescending(game => game.LastPlayed ?? DateTimeOffset.MinValue),
            _ => filtered.OrderByDescending(game => game.AddedAt ?? DateTimeOffset.MinValue)
        };

        var results = filtered.Select(game => ToSummary(game)).ToList();
        return new LibraryResponse(results.Count, results, BuildFacets());
    }

    public async Task<GameDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var game = await games.GetAsync(id, cancellationToken);
        if (game is null)
        {
            return null;
        }

        var copyIds = game.Copies.Select(copy => copy.Id).ToList();
        var achievementRows = await achievements.ListByCopyIdsAsync(copyIds, cancellationToken);
        return ToDetails(game, achievementRows);
    }

    private static bool MatchesSearch(Game game, string term)
    {
        if (game.Title.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        if (game.Developers.Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase))) return true;
        if (game.Publishers.Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase))) return true;
        if (game.Genres.Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase))) return true;
        return game.Copies.Any(copy =>
            copy.ExternalId?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ||
            copy.SourceId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            copy.GetReleasePlatformIds(game.Metadata?.IgdbXboxReleasePlatforms)
                .Any(id => id.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
            copy.StorefrontId.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesFormat(GameCopy copy, IReadOnlyList<string> formats)
    {
        foreach (var format in formats)
        {
            if (format.Equals("unknown", StringComparison.OrdinalIgnoreCase) && copy.Format is null)
            {
                return true;
            }

            if (string.Equals(copy.Format, format, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private LibraryFacets BuildFacets() => new(
        catalog.Platforms
            .OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .Select(item => new FilterOption(item.Id, item.Label))
            .ToList(),
        catalog.Sources
            .OrderBy(item => item.SortOrder)
            .Select(item => new FilterOption(item.Id, item.Label))
            .ToList(),
        catalog.Formats.Select(item => new FilterOption(item.Label, item.Label))
            .Append(new FilterOption("unknown", "Unknown")).ToList(),
        catalog.Statuses
            .OrderBy(status => status.SortOrder)
            .Select(status => new FilterOption(status.Id, status.Label))
            .ToList());

    private GameSummary ToSummary(Game game) => new(
        game.Id,
        game.Title,
        game.SortTitle,
        EffectiveArtwork(game),
        catalog.Status(game.User.StatusId),
        game.Developers,
        game.Publishers,
        game.Genres,
        game.ReleaseDate,
        game.PlaytimeSeconds,
        game.LastPlayed,
        game.AddedAt,
        game.User.Category,
        game.User.Tags,
        AggregateAchievements(game),
        game.Copies
            .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenByDescending(copy => copy.AddedAt)
            .Select(copy => ToCopyDto(copy, [], game.Metadata?.IgdbXboxReleasePlatforms))
            .ToList());

    private GameDetails ToDetails(
        Game game,
        IReadOnlyList<CopyAchievement> achievementRows)
    {
        var achievementsByCopy = achievementRows
            .GroupBy(item => item.CopyId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<CopyAchievement>)group.ToList());

        return new GameDetails(
            game.Id,
            game.Title,
            game.SortTitle,
            EffectiveArtwork(game),
            catalog.Status(game.User.StatusId),
            game.Developers,
            game.Publishers,
            game.Genres,
            game.ReleaseDate,
            game.PlaytimeSeconds,
            game.LastPlayed,
            game.AddedAt,
            AverageCompletion(game),
            game.User.Notes,
            game.User.Rating,
            game.User.Tags,
            game.User.Category,
            game.Metadata,
            game.SelectedArtwork,
            AggregateAchievements(game),
            game.Copies
                .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
                .ThenByDescending(copy => copy.AddedAt)
                .Select(copy => ToCopyDto(
                    copy,
                    achievementsByCopy.GetValueOrDefault(copy.Id) ?? [],
                    game.Metadata?.IgdbXboxReleasePlatforms))
                .ToList());
    }

    private static Artwork EffectiveArtwork(Game game) => new(
        game.SelectedArtwork.CoverUrl ?? game.Artwork.CoverUrl,
        game.SelectedArtwork.HeroUrl ?? game.Artwork.HeroUrl);

    private GameCopyDto ToCopyDto(
        GameCopy copy,
        IReadOnlyList<CopyAchievement> achievementRows,
        IReadOnlyList<string>? xboxReleasePlatforms)
    {
        var progress = copy.AchievementsTotal is int total
            ? new AchievementProgress(copy.AchievementsUnlocked ?? 0, total)
            : null;
        var platforms = copy.GetReleasePlatformIds(xboxReleasePlatforms).Select(catalog.Platform)
            .OrderBy(platform => platform.Label, StringComparer.OrdinalIgnoreCase).ToArray();

        return new GameCopyDto(
            copy.Id,
            catalog.Source(copy.SourceId),
            copy.ExternalId,
            platforms[0],
            platforms,
            catalog.Storefront(copy.StorefrontId),
            copy.Format,
            copy.PlaytimeSeconds,
            copy.LastPlayed,
            copy.AddedAt,
            copy.CompletionPercent,
            progress,
            achievementRows
                .Select(item => new Achievement(
                    item.Id,
                    item.Name,
                    item.Description,
                    item.Unlocked,
                    item.PercentComplete,
                    item.UnlockedAt,
                    item.Hidden))
                .ToList(),
            copy.ProviderData);
    }

    private static AchievementProgress? AggregateAchievements(Game game)
    {
        var unlocked = 0;
        var total = 0;
        var any = false;

        foreach (var copy in game.Copies)
        {
            if (copy.AchievementsTotal is not int copyTotal)
            {
                continue;
            }

            any = true;
            unlocked += copy.AchievementsUnlocked ?? 0;
            total += copyTotal;
        }

        return any ? new AchievementProgress(unlocked, total) : null;
    }

    private static int? AverageCompletion(Game game)
    {
        var percents = game.Copies
            .Where(copy => copy.CompletionPercent.HasValue)
            .Select(copy => copy.CompletionPercent!.Value)
            .ToList();
        return percents.Count == 0 ? null : (int)Math.Round(percents.Average());
    }
}
