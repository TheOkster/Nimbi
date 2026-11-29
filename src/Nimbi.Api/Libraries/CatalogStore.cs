using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public sealed record CatalogSnapshot
{
    public IReadOnlyList<PlatformCatalogItem> Platforms { get; init; } = [];
    public IReadOnlyList<CatalogItem> Sources { get; init; } = [];
    public IReadOnlyList<CatalogItem> Storefronts { get; init; } = [];
    public IReadOnlyList<CompletionStatus> Statuses { get; init; } = [];
    public IReadOnlyList<CatalogItem> Formats { get; init; } = [];
    public IReadOnlyList<CatalogItem> Tags { get; init; } = [];
    public IReadOnlyList<CatalogItem> Categories { get; init; } = [];

    public static CatalogSnapshot Empty { get; } = new();
}

public interface ICatalogStore
{
    Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken);
    Task SaveUserCatalogAsync(CatalogSnapshot userEntries, CancellationToken cancellationToken);
}
