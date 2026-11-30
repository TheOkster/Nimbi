using Nimbi.Api.Models;
using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries;

public sealed record LibraryImportResult(int Added, int Updated, int Imported);

public interface IGameRepository
{
    Task<IReadOnlyList<Game>> ListAsync(CancellationToken cancellationToken);
    Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken);
    bool SetIgdbMatch(Guid id, int? igdbId);
    bool ApplyIgdbMetadata(Guid id, int igdbId, double? rating, GameMetadataPatch patch,
        IReadOnlyList<string>? xboxReleasePlatforms = null);
    bool ApplyIgdbXboxReleasePlatforms(Guid id, int igdbId, IReadOnlyList<string> platformIds);
    bool ApplyIgdbStoreLinks(Guid id, int igdbId, IReadOnlyList<StoreLink> links);
    void RecordUnmatchedIgdbLookups(IReadOnlyList<Guid> ids, DateTimeOffset attemptedAt);
    bool ApplySteamMetadata(Guid id, uint appId, GameMetadataPatch patch, uint? storeAppId = null);
    bool ApplyStoreActivity(Guid copyId, StoreGameActivity activity);
    Guid CreateManual(CreateManualGame request);
    int ImportManual(IReadOnlyList<CreateManualGame> requests);
    bool EditDetails(Guid id, EditGameDetails request);
    bool EditFull(Guid id, EditGameFull request);
    bool EditPersonal(Guid id, EditGamePersonal request);
    bool EditPlaytime(Guid id, EditGamePlaytime request);
    bool Categorize(CategorizeGames request);
    Task<LibraryImportResult> MergeImportedAsync(
        string sourceId,
        IReadOnlyList<ImportedTitle> titles,
        CancellationToken cancellationToken);
}
