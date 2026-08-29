using Nimbi.Api.Models;
using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries;

public sealed record LibraryImportResult(int Added, int Updated, int Imported);

public sealed class OverlayGameRepository(
    SeedGameRepository seed,
    ILibraryOverlayStore overlay) : IGameRepository
{
    private readonly object _gate = new();
    private Dictionary<Guid, Game>? _overlay;

    public async Task<IReadOnlyList<Game>> ListAsync(CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken);
        lock (_gate) return Merge().Values.ToList();
    }

    public async Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken);
        lock (_gate) return Merge().GetValueOrDefault(id);
    }

    public async Task<LibraryImportResult> MergeImportedAsync(
        string sourceId,
        IReadOnlyList<ImportedTitle> titles,
        CancellationToken cancellationToken)
    {
        await EnsureLoadedAsync(cancellationToken);
        int added;
        int updated;

        lock (_gate)
        {
            var games = Merge();
            added = 0;
            updated = 0;

            foreach (var title in titles)
            {
                var existing = games.Values.FirstOrDefault(game =>
                    game.Copies.Any(copy =>
                        copy.SourceId.Equals(sourceId, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(copy.ExternalId, title.ExternalId, StringComparison.OrdinalIgnoreCase)));

                if (existing is null)
                {
                    var created = ToGame(sourceId, title);
                    games[created.Id] = created;
                    _overlay![created.Id] = created;
                    added += 1;
                    continue;
                }

                var next = Patch(existing, sourceId, title);
                games[next.Id] = next;
                _overlay![next.Id] = next;
                updated += 1;
            }
        }

        Dictionary<Guid, Game> snapshot;
        lock (_gate) snapshot = new Dictionary<Guid, Game>(_overlay!);
        await overlay.SaveAsync(snapshot, cancellationToken);
        return new LibraryImportResult(added, updated, added + updated);
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_overlay is not null) return;

        var loaded = await overlay.LoadAsync(cancellationToken);
        lock (_gate)
        {
            _overlay ??= new Dictionary<Guid, Game>(loaded);
        }
    }

    private Dictionary<Guid, Game> Merge()
    {
        var games = seed.Games.ToDictionary(game => game.Id);
        foreach (var (id, game) in _overlay!)
        {
            games[id] = game;
        }

        return games;
    }

    private static Game ToGame(string sourceId, ImportedTitle title)
    {
        var gameId = NimbiId.From($"game:local:{sourceId}:{title.ExternalId}");
        var copyId = NimbiId.From($"copy:local:{sourceId}:{title.ExternalId}");
        return new Game
        {
            Id = gameId,
            Title = title.Title,
            Developers = title.Developers,
            Publishers = title.Publishers,
            Genres = title.Genres,
            ReleaseDate = title.ReleaseDate,
            Artwork = title.Artwork,
            User = new UserLibraryState("backlog", null, null, []),
            Copies = [ToCopy(copyId, sourceId, title)]
        };
    }

    private static Game Patch(Game game, string sourceId, ImportedTitle title)
    {
        var copies = game.Copies.Select(copy =>
        {
            if (!copy.SourceId.Equals(sourceId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(copy.ExternalId, title.ExternalId, StringComparison.OrdinalIgnoreCase))
            {
                return copy;
            }

            return copy with
            {
                PlaytimeMinutes = title.Copy.PlaytimeMinutes,
                LastPlayed = title.Copy.LastPlayed ?? copy.LastPlayed,
                Format = copy.Format ?? title.Copy.Format
            };
        }).ToList();

        return game with
        {
            Artwork = new Artwork(
                game.Artwork.CoverUrl ?? title.Artwork.CoverUrl,
                game.Artwork.HeroUrl ?? title.Artwork.HeroUrl),
            Copies = copies
        };
    }

    private static GameCopy ToCopy(Guid copyId, string sourceId, ImportedTitle title) => new()
    {
        Id = copyId,
        SourceId = sourceId,
        ExternalId = title.ExternalId,
        PlatformId = title.Copy.PlatformId,
        StorefrontId = title.Copy.StorefrontId,
        Format = title.Copy.Format,
        PlaytimeMinutes = title.Copy.PlaytimeMinutes,
        LastPlayed = title.Copy.LastPlayed,
        AddedAt = title.Copy.AddedAt,
        CompletionPercent = title.Copy.CompletionPercent,
        AchievementsUnlocked = title.Copy.AchievementsUnlocked,
        AchievementsTotal = title.Copy.AchievementsTotal,
        Achievements = title.Copy.Achievements,
        PlaySessions = title.Copy.PlaySessions.Select(session => new PlaySession(
            session.StartedAt,
            session.Duration,
            session.Note,
            copyId)).ToList()
    };
}
