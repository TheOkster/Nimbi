using Nimbi.Api.Models;
using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries;

public sealed record LibraryImportResult(int Added, int Updated, int Imported);

public interface IGameRepository
{
    Task<IReadOnlyList<Game>> ListAsync(CancellationToken cancellationToken);
    Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken);
    Guid CreateManual(CreateManualGame request);
    bool EditDetails(Guid id, EditGameDetails request);
    bool EditPersonal(Guid id, EditGamePersonal request);
    bool Categorize(CategorizeGames request);
    Task<LibraryImportResult> MergeImportedAsync(
        string sourceId,
        IReadOnlyList<ImportedTitle> titles,
        CancellationToken cancellationToken);
}
