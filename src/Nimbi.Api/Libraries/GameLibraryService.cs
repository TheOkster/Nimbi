using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public interface IGameLibraryService
{
    Task<LibraryResponse> QueryAsync(LibraryQuery query, CancellationToken cancellationToken);
    Task<GameDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class GameLibraryService(
    IGameRepository games,
    ILibraryCatalog catalog) : IGameLibraryService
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
                game.Copies.Any(copy => query.PlatformIds.Contains(copy.PlatformId, StringComparer.OrdinalIgnoreCase)));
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
            LibrarySort.Title => filtered.OrderBy(game => game.Title, StringComparer.OrdinalIgnoreCase),
            LibrarySort.Playtime => filtered.OrderByDescending(game => game.PlaytimeMinutes),
            LibrarySort.LastPlayed => filtered.OrderByDescending(game => game.LastPlayed ?? DateTimeOffset.MinValue),
            _ => filtered.OrderByDescending(game => game.AddedAt ?? DateTimeOffset.MinValue)
        };

        var results = filtered.Select(ToSummary).ToList();
        return new LibraryResponse(results.Count, results, BuildFacets());
    }

    public async Task<GameDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var game = await games.GetAsync(id, cancellationToken);
        return game is null ? null : ToDetails(game);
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
            copy.PlatformId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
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

            if (Enum.TryParse<CopyFormat>(format, true, out var parsed) && copy.Format == parsed)
            {
                return true;
            }
        }

        return false;
    }

    private LibraryFacets BuildFacets() => new(
        catalog.Platforms
            .OrderBy(item => item.SortOrder)
            .Select(item => new FilterOption(item.Id, item.Label))
            .ToList(),
        catalog.Sources
            .OrderBy(item => item.SortOrder)
            .Select(item => new FilterOption(item.Id, item.Label))
            .ToList(),
        [
            new FilterOption("Digital", "Digital"),
            new FilterOption("Physical", "Physical"),
            new FilterOption("unknown", "Unknown")
        ],
        catalog.Statuses
            .OrderBy(status => status.SortOrder)
            .Select(status => new FilterOption(status.Id, status.Label))
            .ToList());

    private GameSummary ToSummary(Game game) => new(
        game.Id,
        game.Title,
        game.Artwork,
        catalog.Status(game.User.StatusId),
        game.Developers,
        game.Publishers,
        game.Genres,
        game.ReleaseDate,
        game.PlaytimeMinutes,
        game.LastPlayed,
        game.AddedAt,
        AggregateAchievements(game),
        game.Copies
            .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenByDescending(copy => copy.AddedAt)
            .Select(ToCopyDto)
            .ToList());

    private GameDetails ToDetails(Game game) => new(
        game.Id,
        game.Title,
        game.Artwork,
        catalog.Status(game.User.StatusId),
        game.Developers,
        game.Publishers,
        game.Genres,
        game.ReleaseDate,
        game.PlaytimeMinutes,
        game.LastPlayed,
        game.AddedAt,
        AverageCompletion(game),
        game.User.Notes,
        game.User.Rating,
        game.User.Tags,
        AggregateAchievements(game),
        game.Copies
            .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenByDescending(copy => copy.AddedAt)
            .Select(ToCopyDto)
            .ToList());

    private GameCopyDto ToCopyDto(GameCopy copy)
    {
        var progress = copy.TotalAchievementCount is int total
            ? new AchievementProgress(copy.UnlockedAchievementCount, total)
            : null;

        return new GameCopyDto(
            copy.Id,
            catalog.Source(copy.SourceId),
            copy.ExternalId,
            catalog.Platform(copy.PlatformId),
            catalog.Storefront(copy.StorefrontId),
            copy.Format,
            copy.PlaytimeMinutes,
            copy.LastPlayed,
            copy.AddedAt,
            copy.CompletionPercent,
            progress,
            copy.Achievements,
            copy.PlaySessions.Select(session => new PlaySessionDto(
                session.StartedAt,
                (int)session.Duration.TotalMinutes,
                session.Note,
                session.CopyId,
                catalog.Source(copy.SourceId).Label)).ToList());
    }

    private static AchievementProgress? AggregateAchievements(Game game)
    {
        var unlocked = 0;
        var total = 0;
        var any = false;

        foreach (var copy in game.Copies)
        {
            if (copy.TotalAchievementCount is not int copyTotal)
            {
                continue;
            }

            any = true;
            unlocked += copy.UnlockedAchievementCount;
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
