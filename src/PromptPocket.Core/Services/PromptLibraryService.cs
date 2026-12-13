using PromptPocket.Core.Models;

namespace PromptPocket.Core.Services;

public sealed class PromptLibraryService(IPromptRepository repository)
{
    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        repository.InitializeAsync(cancellationToken);

    public Task<IReadOnlyList<PromptEntry>> GetAllAsync(
        bool includeDeleted = false,
        CancellationToken cancellationToken = default) =>
        repository.GetAllAsync(includeDeleted, cancellationToken);

    public async Task<IReadOnlyList<PromptEntry>> GetDeletedAsync(CancellationToken cancellationToken = default)
    {
        var prompts = await repository.GetAllAsync(includeDeleted: true, cancellationToken);
        return prompts.Where(prompt => prompt.IsDeleted).ToArray();
    }

    public async Task SaveAsync(PromptEntry prompt, CancellationToken cancellationToken = default)
    {
        prompt.Title = prompt.Title.Trim();
        prompt.Tags = prompt.Tags.Trim();

        if (string.IsNullOrWhiteSpace(prompt.Title))
        {
            throw new ArgumentException("请填写标题。", nameof(prompt));
        }

        if (string.IsNullOrWhiteSpace(prompt.Body))
        {
            throw new ArgumentException("请填写提示词正文。", nameof(prompt));
        }

        if (prompt.Title.Length > 120)
        {
            throw new ArgumentException("标题最多 120 个字符。", nameof(prompt));
        }

        prompt.UpdatedUtc = DateTimeOffset.UtcNow;
        await repository.SaveAsync(prompt, cancellationToken);
    }

    public Task SetDeletedAsync(Guid id, bool isDeleted, CancellationToken cancellationToken = default) =>
        repository.SetDeletedAsync(id, isDeleted, cancellationToken);

    public Task DeletePermanentlyAsync(Guid id, CancellationToken cancellationToken = default) =>
        repository.DeletePermanentlyAsync(id, cancellationToken);

    public Task<int> DeleteExpiredAsync(TimeSpan retentionPeriod, CancellationToken cancellationToken = default) =>
        repository.DeleteExpiredAsync(DateTimeOffset.UtcNow - retentionPeriod, cancellationToken);

    public Task SetFavoriteAsync(Guid id, bool isFavorite, CancellationToken cancellationToken = default) =>
        repository.SetFavoriteAsync(id, isFavorite, cancellationToken);

    public Task MarkUsedAsync(Guid id, CancellationToken cancellationToken = default) =>
        repository.MarkUsedAsync(id, DateTimeOffset.UtcNow, cancellationToken);

    public IReadOnlyList<PromptEntry> Filter(
        IEnumerable<PromptEntry> prompts,
        string? searchText,
        PromptFilter filter)
    {
        var query = searchText?.Trim();
        var matches = prompts.Where(prompt => filter switch
        {
            PromptFilter.Favorites => !prompt.IsDeleted && prompt.IsFavorite,
            PromptFilter.Recent => !prompt.IsDeleted && prompt.LastUsedUtc.HasValue,
            PromptFilter.RecycleBin => prompt.IsDeleted,
            _ => !prompt.IsDeleted
        });

        if (!string.IsNullOrEmpty(query))
        {
            matches = matches.Where(prompt =>
                prompt.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || prompt.Body.Contains(query, StringComparison.OrdinalIgnoreCase)
                || prompt.Tags.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        if (filter == PromptFilter.Recent)
        {
            return matches.OrderByDescending(prompt => prompt.LastUsedUtc)
                .ThenByDescending(prompt => prompt.UpdatedUtc)
                .ToArray();
        }

        if (filter == PromptFilter.RecycleBin)
        {
            return matches.OrderByDescending(prompt => prompt.DeletedUtc)
                .ThenByDescending(prompt => prompt.UpdatedUtc)
                .ToArray();
        }

        return matches.OrderByDescending(prompt => prompt.IsFavorite)
                .ThenByDescending(prompt => prompt.LastUsedUtc ?? DateTimeOffset.MinValue)
                .ThenByDescending(prompt => prompt.UpdatedUtc)
                .ToArray();
    }
}
