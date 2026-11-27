using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources;

/// <summary>
/// A store or launcher that can contribute copies into the library.
/// Importers return source-owned data only — never user notes, ratings, status,
/// or achievement lists.
/// </summary>
public interface ISourceConnector
{
    string SourceId { get; }
    string DisplayName { get; }
    Task<IReadOnlyList<ImportedTitle>> ImportAsync(string externalAccountId, CancellationToken cancellationToken);
}

public sealed record ImportedTitle(
    string Title,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres,
    DateOnly? ReleaseDate,
    Artwork Artwork,
    ImportedCopy Copy);

public sealed record ImportedCopy(
    string PlatformId,
    string StorefrontId,
    CopyFormat? Format,
    long PlaytimeSeconds,
    DateTimeOffset? LastPlayed,
    DateTimeOffset AddedAt,
    string ExternalId,
    int? CompletionPercent,
    int? AchievementsUnlocked,
    int? AchievementsTotal,
    bool HasPlaytime = true,
    IReadOnlyDictionary<string, JsonElement>? ProviderData = null);
