using PromptPocket.Core.Models;

namespace PromptPocket.Core.Services;

public interface IPromptRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PromptEntry>> GetAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default);

    Task SaveAsync(PromptEntry prompt, CancellationToken cancellationToken = default);

    Task SetDeletedAsync(Guid id, bool isDeleted, CancellationToken cancellationToken = default);

    Task DeletePermanentlyAsync(Guid id, CancellationToken cancellationToken = default);

    Task<int> DeleteExpiredAsync(DateTimeOffset deletedBeforeUtc, CancellationToken cancellationToken = default);

    Task SetFavoriteAsync(Guid id, bool isFavorite, CancellationToken cancellationToken = default);

    Task MarkUsedAsync(Guid id, DateTimeOffset usedUtc, CancellationToken cancellationToken = default);
}
