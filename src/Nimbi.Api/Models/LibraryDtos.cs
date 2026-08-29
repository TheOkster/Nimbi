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

public sealed record GameCopyDto(
    Guid Id,
    CatalogItem Source,
    string? ExternalId,
    CatalogItem Platform,
    CatalogItem Storefront,
    CopyFormat? Format,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset AddedAt,
    int? CompletionPercent,
    AchievementProgress? Achievements,
    IReadOnlyList<Achievement> AchievementList);

public sealed record GameSummary(
    Guid Id,
    string Title,
    Artwork Artwork,
    CompletionStatus Status,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres,
    DateOnly? ReleaseDate,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset? AddedAt,
    AchievementProgress? Achievements,
    IReadOnlyList<GameCopyDto> Copies);

public sealed record GameDetails(
    Guid Id,
    string Title,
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
