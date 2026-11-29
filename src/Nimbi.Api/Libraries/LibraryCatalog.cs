using System.Text.RegularExpressions;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public sealed record CreateCatalogItemRequest(string Label, string? ShortLabel, string? IconUrl);
public sealed record CreateCompletionStatusRequest(string Label);

public interface ILibraryCatalog
{
    IReadOnlyList<PlatformCatalogItem> Platforms { get; }
    IReadOnlyList<CatalogItem> Sources { get; }
    IReadOnlyList<CatalogItem> Storefronts { get; }
    IReadOnlyList<CompletionStatus> Statuses { get; }
    IReadOnlyList<CatalogItem> Formats { get; }
    CatalogSnapshot Snapshot { get; }

    PlatformCatalogItem Platform(string id);
    CatalogItem Source(string id);
    CatalogItem Storefront(string id);
    CompletionStatus Status(string id);

    Task<PlatformCatalogItem> AddPlatformAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken);
    Task<CatalogItem> AddSourceAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken);
    Task<CatalogItem> AddStorefrontAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken);
    Task<CompletionStatus> AddStatusAsync(CreateCompletionStatusRequest request, CancellationToken cancellationToken);
    Task<CatalogItem> AddMetadataAsync(string kind, CreateCatalogItemRequest request, CancellationToken cancellationToken);
}

public sealed class LibraryCatalog : ILibraryCatalog
{
    private readonly ICatalogStore _store;
    private readonly object _gate = new();
    private CatalogSnapshot _snapshot = CatalogSnapshot.Empty;

    public LibraryCatalog(ICatalogStore store)
    {
        _store = store;
        _snapshot = store.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        _snapshot = _snapshot with { Formats = new[] {
            new CatalogItem("Digital", "Digital", "DIG", null, 0, true),
            new CatalogItem("Physical", "Physical", "PHY", null, 1, true)
        }.Concat(_snapshot.Formats).ToArray() };
    }

    public IReadOnlyList<PlatformCatalogItem> Platforms => Snapshot.Platforms;
    public IReadOnlyList<CatalogItem> Sources => Snapshot.Sources;
    public IReadOnlyList<CatalogItem> Storefronts => Snapshot.Storefronts;
    public IReadOnlyList<CompletionStatus> Statuses => Snapshot.Statuses;
    public IReadOnlyList<CatalogItem> Formats => Snapshot.Formats;

    public CatalogSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot with { Platforms = SortPlatforms(_snapshot.Platforms) };
            }
        }
    }

    public PlatformCatalogItem Platform(string id) => ResolvePlatform(Snapshot.Platforms, id);
    public CatalogItem Source(string id) => Resolve(Snapshot.Sources, id, "Unknown source");
    public CatalogItem Storefront(string id) => Resolve(Snapshot.Storefronts, id, "Unknown storefront");

    public CompletionStatus Status(string id)
    {
        var match = Snapshot.Statuses.FirstOrDefault(item =>
            item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        return match ?? new CompletionStatus(id, id, CompletionStatus.DefaultAccent, int.MaxValue, false);
    }

    public async Task<PlatformCatalogItem> AddPlatformAsync(
        CreateCatalogItemRequest request,
        CancellationToken cancellationToken)
    {
        var label = ValidateAndTrimLabel(request.Label);
        PlatformCatalogItem created;

        lock (_gate)
        {
            var id = MakeUniqueId(_snapshot.Platforms.Select(item => item.Id), label);
            created = new PlatformCatalogItem(
                id,
                label,
                string.IsNullOrWhiteSpace(request.ShortLabel) ? ShortLabelFrom(label) : request.ShortLabel.Trim(),
                string.IsNullOrWhiteSpace(request.IconUrl) ? null : request.IconUrl.Trim(),
                false);
            _snapshot = _snapshot with { Platforms = _snapshot.Platforms.Append(created).ToList() };
        }

        await PersistUserCatalogAsync(cancellationToken);
        return created;
    }

    public Task<CatalogItem> AddSourceAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken)
        => AddItemAsync(request, current => current.Sources, (current, items) => current with { Sources = items }, cancellationToken);

    public Task<CatalogItem> AddStorefrontAsync(CreateCatalogItemRequest request, CancellationToken cancellationToken)
        => AddItemAsync(request, current => current.Storefronts, (current, items) => current with { Storefronts = items }, cancellationToken);

    public Task<CatalogItem> AddMetadataAsync(string kind, CreateCatalogItemRequest request, CancellationToken cancellationToken) => kind switch
    {
        "formats" => AddItemAsync(request, current => current.Formats, (current, items) => current with { Formats = items }, cancellationToken),
        "tags" => AddItemAsync(request, current => current.Tags, (current, items) => current with { Tags = items }, cancellationToken),
        "categories" => AddItemAsync(request, current => current.Categories, (current, items) => current with { Categories = items }, cancellationToken),
        _ => throw new ArgumentException("Unknown metadata type.")
    };

    public async Task<CompletionStatus> AddStatusAsync(
        CreateCompletionStatusRequest request,
        CancellationToken cancellationToken)
    {
        var label = ValidateAndTrimLabel(request.Label);
        CompletionStatus created;

        lock (_gate)
        {
            var id = MakeUniqueId(_snapshot.Statuses.Select(item => item.Id), label);
            created = new CompletionStatus(
                id,
                label,
                CompletionStatus.DefaultAccent,
                NextSort(_snapshot.Statuses.Select(item => item.SortOrder)),
                false);
            _snapshot = _snapshot with { Statuses = _snapshot.Statuses.Append(created).ToList() };
        }

        await PersistUserCatalogAsync(cancellationToken);
        return created;
    }

    private async Task<CatalogItem> AddItemAsync(
        CreateCatalogItemRequest request,
        Func<CatalogSnapshot, IReadOnlyList<CatalogItem>> read,
        Func<CatalogSnapshot, IReadOnlyList<CatalogItem>, CatalogSnapshot> write,
        CancellationToken cancellationToken)
    {
        var label = ValidateAndTrimLabel(request.Label);
        CatalogItem created;

        lock (_gate)
        {
            var existing = read(_snapshot);
            var id = MakeUniqueId(existing.Select(item => item.Id), label);
            created = new CatalogItem(
                id,
                label,
                string.IsNullOrWhiteSpace(request.ShortLabel) ? ShortLabelFrom(label) : request.ShortLabel.Trim(),
                string.IsNullOrWhiteSpace(request.IconUrl) ? null : request.IconUrl.Trim(),
                NextSort(existing.Select(item => item.SortOrder)),
                false);
            _snapshot = write(_snapshot, existing.Append(created).ToList());
        }

        await PersistUserCatalogAsync(cancellationToken);
        return created;
    }

    private Task PersistUserCatalogAsync(CancellationToken cancellationToken)
    {
        CatalogSnapshot user;
        lock (_gate)
        {
            user = new CatalogSnapshot
            {
                Platforms = _snapshot.Platforms.Where(item => !item.BuiltIn).ToList(),
                Sources = _snapshot.Sources.Where(item => !item.BuiltIn).ToList(),
                Storefronts = _snapshot.Storefronts.Where(item => !item.BuiltIn).ToList(),
                Statuses = _snapshot.Statuses.Where(item => !item.BuiltIn).ToList(),
                Formats = _snapshot.Formats.Where(item => !item.BuiltIn).ToList(),
                Tags = _snapshot.Tags.Where(item => !item.BuiltIn).ToList(),
                Categories = _snapshot.Categories.Where(item => !item.BuiltIn).ToList()
            };
        }

        return _store.SaveUserCatalogAsync(user, cancellationToken);
    }

    private static string ValidateAndTrimLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("A label is required.", nameof(label));
        }

        return label.Trim();
    }

    private static int NextSort(IEnumerable<int> orders) => orders.DefaultIfEmpty(-1).Max() + 1;

    private static IReadOnlyList<PlatformCatalogItem> SortPlatforms(IEnumerable<PlatformCatalogItem> platforms) =>
        platforms.OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase).ToList();

    private static string ShortLabelFrom(string label)
    {
        var compact = new string(label.Where(char.IsLetterOrDigit).ToArray());
        if (compact.Length == 0) return "NEW";
        return compact.Length <= 4 ? compact.ToUpperInvariant() : compact[..3].ToUpperInvariant();
    }

    private static string MakeUniqueId(IEnumerable<string> existing, string label)
    {
        var used = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var baseId = MakeIdFromLabel(label);
        if (string.IsNullOrEmpty(baseId)) baseId = "custom";

        var candidate = baseId;
        var suffix = 2;
        while (used.Contains(candidate))
        {
            candidate = $"{baseId}-{suffix}";
            suffix += 1;
        }

        return candidate;
    }

    private static string MakeIdFromLabel(string label)
    {
        var normalized = Regex.Replace(label.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-");
        return normalized.Trim('-');
    }

    private static CatalogItem Resolve(IReadOnlyList<CatalogItem> items, string id, string fallbackLabel)
    {
        var match = items.FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match;

        var shortLabel = id.Length == 0 ? "?" : id[..Math.Min(3, id.Length)].ToUpperInvariant();
        return new CatalogItem(id, fallbackLabel, shortLabel, null, int.MaxValue, false);
    }

    private static PlatformCatalogItem ResolvePlatform(IReadOnlyList<PlatformCatalogItem> items, string id)
    {
        var match = items.FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match;

        var shortLabel = id.Length == 0 ? "?" : id[..Math.Min(3, id.Length)].ToUpperInvariant();
        return new PlatformCatalogItem(id, "Unknown platform", shortLabel, null, false);
    }
}
