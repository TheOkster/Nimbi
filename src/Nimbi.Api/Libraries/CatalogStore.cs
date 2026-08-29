using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public sealed record CatalogSnapshot
{
    public IReadOnlyList<CatalogItem> Platforms { get; init; } = [];
    public IReadOnlyList<CatalogItem> Sources { get; init; } = [];
    public IReadOnlyList<CatalogItem> Storefronts { get; init; } = [];
    public IReadOnlyList<CompletionStatus> Statuses { get; init; } = [];

    public static CatalogSnapshot Empty { get; } = new();
}

public interface ICatalogStore
{
    Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken);
    Task SaveUserCatalogAsync(CatalogSnapshot userEntries, CancellationToken cancellationToken);
}

public sealed class FileCatalogStore(IWebHostEnvironment environment) : ICatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private string DefaultsPath => Path.Combine(environment.ContentRootPath, "Data", "catalogs.defaults.json");
    private string UserPath => Path.Combine(environment.ContentRootPath, "Data", "catalogs.user.json");

    public async Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var defaults = await ReadAsync(DefaultsPath, cancellationToken);
        var user = await ReadAsync(UserPath, cancellationToken);
        return Merge(defaults, user);
    }

    public async Task SaveUserCatalogAsync(CatalogSnapshot userEntries, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UserPath)!);
        await using var stream = File.Create(UserPath);
        await JsonSerializer.SerializeAsync(stream, userEntries, JsonOptions, cancellationToken);
    }

    private static async Task<CatalogSnapshot> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return CatalogSnapshot.Empty;
        }

        await using var stream = File.OpenRead(path);
        var parsed = await JsonSerializer.DeserializeAsync<CatalogSnapshot>(stream, JsonOptions, cancellationToken);
        return Normalize(parsed);
    }

    private static CatalogSnapshot Normalize(CatalogSnapshot? snapshot) => new()
    {
        Platforms = snapshot?.Platforms ?? [],
        Sources = snapshot?.Sources ?? [],
        Storefronts = snapshot?.Storefronts ?? [],
        Statuses = snapshot?.Statuses ?? []
    };

    private static CatalogSnapshot Merge(CatalogSnapshot defaults, CatalogSnapshot user) => new()
    {
        Platforms = MergeItems(defaults.Platforms, user.Platforms),
        Sources = MergeItems(defaults.Sources, user.Sources),
        Storefronts = MergeItems(defaults.Storefronts, user.Storefronts),
        Statuses = MergeStatuses(defaults.Statuses, user.Statuses)
    };

    private static IReadOnlyList<CatalogItem> MergeItems(
        IReadOnlyList<CatalogItem> builtIn,
        IReadOnlyList<CatalogItem> extra)
    {
        var ids = builtIn.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return builtIn
            .Concat(extra.Where(item => !ids.Contains(item.Id)))
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<CompletionStatus> MergeStatuses(
        IReadOnlyList<CompletionStatus> builtIn,
        IReadOnlyList<CompletionStatus> extra)
    {
        var ids = builtIn.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return builtIn
            .Concat(extra.Where(item => !ids.Contains(item.Id)))
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
