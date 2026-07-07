namespace OilBot.Demo.Entities;

public sealed class BotMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long TelegramUserId { get; set; }

    public string Role { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
