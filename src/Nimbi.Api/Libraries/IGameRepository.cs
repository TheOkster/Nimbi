using Nimbi.Api.Models;
using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries;

public interface IGameRepository
{
    Task<IReadOnlyList<Game>> ListAsync(CancellationToken cancellationToken);
    Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<LibraryImportResult> MergeImportedAsync(
        string sourceId,
        IReadOnlyList<ImportedTitle> titles,
        CancellationToken cancellationToken);
}
