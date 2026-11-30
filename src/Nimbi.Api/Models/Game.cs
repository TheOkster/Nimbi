using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nimbi.Api.Models;

public sealed record Artwork(string? CoverUrl, string? HeroUrl)
{
    public static Artwork None { get; } = new(null, null);
}

public sealed record UserLibraryState(
    string StatusId,
    string? Notes,
    int? Rating,
    IReadOnlyList<string> Tags,
    string Category = "Uncategorized");

public sealed record GameMetadata(
    string? Description,
    int? IgdbId,
    double? IgdbRating,
    bool? IgdbMetadataComplete,
    IReadOnlyList<string>? Artworks,
    IReadOnlyList<string>? Screenshots,
    long? PlaytimeTwoWeeksSeconds,
    uint? SteamAppId = null,
    uint? SteamMetadataAppId = null,
    DateTimeOffset? IgdbAutoLookupAt = null,
    IReadOnlyList<string>? IgdbXboxReleasePlatforms = null,
    IReadOnlyList<StoreLink>? IgdbStoreLinks = null,
    long? ManualPlaytimeSeconds = null,
    long? PlaytimeAdjustmentSeconds = null,
    int? PersonalRatingPercent = null,
    string? Series = null,
    string? AgeRating = null,
    double? CriticRating = null,
    double? CommunityRating = null);

public sealed record StoreLink(string Store, string Url, string? ExternalId);

public sealed record GameMetadataPatch(string? Description, DateOnly? ReleaseDate,
    Artwork Artwork, IReadOnlyList<string> Artworks, IReadOnlyList<string> Screenshots,
    IReadOnlyList<string> Genres, IReadOnlyList<string> Developers, IReadOnlyList<string> Publishers);

public sealed record Achievement(
    string Id,
    string Name,
    string Description,
    bool Unlocked,
    int PercentComplete,
    DateTimeOffset? UnlockedAt,
    bool Hidden = false);

public sealed record CopyAchievement(
    Guid CopyId,
    string Id,
    string Name,
    string Description,
    bool Unlocked,
    int PercentComplete,
    DateTimeOffset? UnlockedAt,
    bool Hidden = false);

public sealed record GameCopy
{
    internal const string SupportedPlatformIdsKey = "supportedPlatformIds";
    internal const string UserPlatformIdsKey = "userPlatformIds";
    internal bool HasUserPlatforms => ReadPlatformIds(UserPlatformIdsKey) is { Length: > 0 };

    public IReadOnlyList<string> GetReleasePlatformIds(IReadOnlyList<string>? releasePlatforms) =>
        Sources.Xbox.XboxPlatforms.GetReleasePlatformIds(this, releasePlatforms);

    public IReadOnlyList<string> GetPlatformIds()
    {
        if (ReadPlatformIds(UserPlatformIdsKey) is { Length: > 0 } selected) return selected;
        return Sources.Xbox.XboxPlatforms.GetReportedPlatformIds(this);
    }

    internal string[]? ReadPlatformIds(string key)
    {
        if (!ProviderData.TryGetValue(key, out var platforms) || platforms.ValueKind != JsonValueKind.Array)
            return null;
        return platforms.EnumerateArray().Where(platform => platform.ValueKind == JsonValueKind.String)
            .Select(platform => platform.GetString()).OfType<string>().Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public required Guid Id { get; init; }
    public required string SourceId { get; init; }
    public string? ExternalId { get; init; }
    public required string PlatformId { get; init; }
    public required string StorefrontId { get; init; }
    public string? Format { get; init; }
    public long PlaytimeSeconds { get; init; }
    public DateTimeOffset? LastPlayed { get; init; }
    public required DateTimeOffset AddedAt { get; init; }
    public int? CompletionPercent { get; init; }
    public int? AchievementsUnlocked { get; init; }
    public int? AchievementsTotal { get; init; }
    public IReadOnlyDictionary<string, JsonElement> ProviderData { get; init; } =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);
}

public sealed record Game
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string? SortTitle { get; init; }
    public IReadOnlyList<string> Developers { get; init; } = [];
    public IReadOnlyList<string> Publishers { get; init; } = [];
    public IReadOnlyList<string> Genres { get; init; } = [];
    public DateOnly? ReleaseDate { get; init; }
    public Artwork Artwork { get; init; } = Artwork.None;
    [JsonIgnore]
    public Artwork SelectedArtwork { get; init; } = Artwork.None;
    public required UserLibraryState User { get; init; }
    public GameMetadata? Metadata { get; init; }
    public IReadOnlyList<GameCopy> Copies { get; init; } = [];

    [JsonIgnore]
    public long PlaytimeSeconds => Metadata?.ManualPlaytimeSeconds ??
        (long)Math.Clamp(Copies.Sum(copy => (decimal)copy.PlaytimeSeconds) + (Metadata?.PlaytimeAdjustmentSeconds ?? 0), 0, long.MaxValue);

    [JsonIgnore]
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

    [JsonIgnore]
    public DateTimeOffset? AddedAt => Copies.Count == 0
        ? null
        : Copies.Min(copy => copy.AddedAt);

    [JsonIgnore]
    public GameCopy? PrimaryCopy => Copies
        .OrderByDescending(copy => copy.LastPlayed ?? DateTimeOffset.MinValue)
        .ThenByDescending(copy => copy.AddedAt)
        .FirstOrDefault();
}
