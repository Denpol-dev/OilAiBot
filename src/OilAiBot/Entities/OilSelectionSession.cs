namespace OilAiBot.Entities;

public sealed class OilSelectionSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long TelegramUserId { get; set; }

    public string VehicleSummary { get; set; } = string.Empty;

    public string RecommendationNote { get; set; } = string.Empty;

    public string ProductsJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
