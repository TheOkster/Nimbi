namespace Nimbi.Api.Models;

public sealed record Artwork(string? CoverUrl, string? HeroUrl)
{
    public static Artwork None { get; } = new(null, null);
}

public sealed record UserLibraryState(
    string StatusId,
    string? Notes,
    int? Rating,
    IReadOnlyList<string> Tags);

public sealed record Achievement(
    string Id,
    string Name,
    string Description,
    bool Unlocked,
    int PercentComplete,
    DateTimeOffset? UnlockedAt);

public sealed record PlaySession(
    DateTimeOffset StartedAt,
    TimeSpan Duration,
    string? Note,
    Guid CopyId);

public sealed record GameCopy
{
    public required Guid Id { get; init; }
    public required string SourceId { get; init; }
    public string? ExternalId { get; init; }
    public required string PlatformId { get; init; }
    public required string StorefrontId { get; init; }
    public CopyFormat? Format { get; init; }
    public int PlaytimeMinutes { get; init; }
    public DateTimeOffset? LastPlayed { get; init; }
    public required DateTimeOffset AddedAt { get; init; }
    public int? CompletionPercent { get; init; }
    public int? AchievementsUnlocked { get; init; }
    public int? AchievementsTotal { get; init; }
    public IReadOnlyList<Achievement> Achievements { get; init; } = [];
    public IReadOnlyList<PlaySession> PlaySessions { get; init; } = [];

    public int UnlockedAchievementCount =>
        AchievementsUnlocked ?? Achievements.Count(item => item.Unlocked);

    public int? TotalAchievementCount =>
        AchievementsTotal ?? (Achievements.Count == 0 ? null : Achievements.Count);
}

public sealed record Game
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Developers { get; init; } = [];
    public IReadOnlyList<string> Publishers { get; init; } = [];
    public IReadOnlyList<string> Genres { get; init; } = [];
    public DateOnly? ReleaseDate { get; init; }
    public Artwork Artwork { get; init; } = Artwork.None;
    public required UserLibraryState User { get; init; }
    public IReadOnlyList<GameCopy> Copies { get; init; } = [];

    public int PlaytimeMinutes => Copies.Sum(copy => copy.PlaytimeMinutes);

    public DateTimeOffset? LastPlayed
    {
        get
        {
            var played = Copies
                .Where(copy => copy.LastPlayed.HasValue)
                .Select(copy => copy.LastPlayed!.Value)
                .ToList();
            return played.Count == 0 ? null : played.Max();
        }
    }

    public DateTimeOffset? AddedAt => Copies.Count == 0
        ? null
        : Copies.Min(copy => copy.AddedAt);

    public GameCopy? PrimaryCopy => Copies
        .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
        .ThenByDescending(copy => copy.AddedAt)
        .FirstOrDefault();
}
