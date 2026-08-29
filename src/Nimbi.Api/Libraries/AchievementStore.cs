using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries;

public interface IAchievementStore
{
    Task<IReadOnlyList<CopyAchievement>> ListByCopyIdsAsync(
        IReadOnlyCollection<Guid> copyIds,
        CancellationToken cancellationToken);
}
