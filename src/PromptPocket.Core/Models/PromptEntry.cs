namespace PromptPocket.Core.Models;

public sealed class PromptEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string Tags { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsDeleted { get; set; }

    public DateTimeOffset? DeletedUtc { get; set; }

    public bool IsFavorite { get; set; }

    public DateTimeOffset? LastUsedUtc { get; set; }

    public int UseCount { get; set; }
}
