using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources.Nintendo;

public sealed class NintendoLibraryImport
{
    public const string PortalUrl = "https://accounts.nintendo.com/portal/vgcs/";
    private readonly SqliteGameRepository _library;
    private readonly IgdbAutoEnrichment _metadata;
    private readonly LibraryUpdates _updates;

    internal NintendoLibraryImport(SqliteGameRepository library,
        IgdbAutoEnrichment metadata, LibraryUpdates updates)
    {
        _library = library;
        _metadata = metadata;
        _updates = updates;
    }

    public NintendoImportResult Import(string portalJson, CancellationToken ct)
    {
        var cards = NintendoPortalCards.Read(portalJson);
        var mapped = NintendoCardMapper.Map(cards, DateTimeOffset.UtcNow, ct);
        var result = _library.MergeNintendo(mapped.Titles.Values, mapped.Content, ct);
        var issues = mapped.Issues.Concat(result.Unlinked.Select(item => new NintendoImportIssue(item.Title,
            "Nintendo did not provide enough information to add the base game."))).ToArray();
        if (result.Games.Imported > 0 || result.Linked > 0) _updates.NotifyUpdated();
        if (result.Games.Imported > 0) _metadata.Request();

        return new(result.Games.Added, result.Games.Updated, result.Linked, mapped.Borrowed, issues, result.InferredBaseAdded);
    }

    public void ReportLaunchSync(string state, string? message = null) =>
        _updates.SetProviderSync("nintendo", state, message);
}

public sealed record NintendoImportIssue(string Title, string Reason);
public sealed record NintendoImportResult(int Added, int Updated, int LinkedContent, int Borrowed,
    IReadOnlyList<NintendoImportIssue> Issues, int InferredBaseAdded);
