using System.Text.Json;

namespace Nimbi.Api.Models;

public sealed record LibraryQuery(
    string? Search,
    IReadOnlyList<string> PlatformIds,
    IReadOnlyList<string> SourceIds,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> StatusIds,
    LibrarySort Sort);

public sealed record FilterOption(string Id, string Label);

public sealed record AchievementProgress(int Unlocked, int Total);

public sealed record CreateManualGame(string Title, string PlatformId, string StorefrontId, string? Format, string? CoverUrl);
public sealed record EditGameDetails(string StatusId, string? Category, IReadOnlyList<string>? Tags,
    Guid? CopyId, string? PlatformId, string StorefrontId, string? Format, IReadOnlyList<string>? PlatformIds = null, string? SortTitle = null);
public sealed record EditGamePersonal(string? Notes, int? Rating, int? RatingPercent = null);
public sealed record EditGamePlaytime(long? PlaytimeSeconds, long? AdjustmentSeconds = null);
public sealed record EditGameFull(EditGameDetails Details, string Title, string? Description, DateOnly? ReleaseDate,
    IReadOnlyList<string>? Developers, IReadOnlyList<string>? Publishers, IReadOnlyList<string>? Genres,
    string? Series, string? AgeRating, double? CriticRating, double? CommunityRating,
    string? Notes, int? RatingPercent, long? PlaytimeSeconds, long? PlaytimeAdjustmentSeconds, int? IgdbId);
public sealed record CategorizeGames(IReadOnlyList<Guid> GameIds, string? Category);

public sealed record GameCopyDto(
    Guid Id,
    CatalogItem Source,
    string? ExternalId,
    PlatformCatalogItem Platform,
    IReadOnlyList<PlatformCatalogItem> Platforms,
    CatalogItem Storefront,
    string? Format,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset AddedAt,
    int? CompletionPercent,
    AchievementProgress? Achievements,
    IReadOnlyList<Achievement> AchievementList,
    IReadOnlyDictionary<string, JsonElement> ProviderData);

public sealed record GameSummary(
    Guid Id,
    string Title,
    string? SortTitle,
    Artwork Artwork,
    CompletionStatus Status,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres,
    DateOnly? ReleaseDate,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset? AddedAt,
    string Category,
    IReadOnlyList<string> Tags,
    AchievementProgress? Achievements,
    IReadOnlyList<GameCopyDto> Copies);

public sealed record GameDetails(
    Guid Id,
    string Title,
    string? SortTitle,
    Artwork Artwork,
    CompletionStatus Status,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres,
    DateOnly? ReleaseDate,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset? AddedAt,
    int? CompletionPercent,
    string? Notes,
    int? Rating,
    IReadOnlyList<string> Tags,
    string Category,
    GameMetadata? Metadata,
    Artwork SelectedArtwork,
    AchievementProgress? Achievements,
    IReadOnlyList<GameCopyDto> Copies);

public sealed record LibraryFacets(
    IReadOnlyList<FilterOption> Platforms,
    IReadOnlyList<FilterOption> Sources,
    IReadOnlyList<FilterOption> Formats,
    IReadOnlyList<FilterOption> Statuses);

public sealed record LibraryResponse(
    int Total,
    IReadOnlyList<GameSummary> Games,
    LibraryFacets Facets);
