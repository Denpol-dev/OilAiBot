namespace OilAiBot.Models;

public sealed record TelegramUserContext(
    long TelegramUserId,
    string? Username = null,
    string? FirstName = null,
    string? LastName = null);
