namespace OilAiBot.Entities;

public sealed class ManagerLead
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long TelegramUserId { get; set; }

    public string? TelegramUsername { get; set; }

    public string? TelegramFirstName { get; set; }

    public string? TelegramLastName { get; set; }

    public string VehicleSummary { get; set; } = string.Empty;

    public string ProductsJson { get; set; } = string.Empty;

    public string? ClientMessage { get; set; }

    public string ManagerEmails { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string? ErrorMessage { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
