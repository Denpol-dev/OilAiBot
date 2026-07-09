using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IDialogService
{
    Task<string> ProcessUserMessageAsync(
        long telegramUserId,
        string userText,
        CancellationToken cancellationToken);

    Task<string> ProcessUserMessageAsync(
        TelegramUserContext userContext,
        string userText,
        CancellationToken cancellationToken);
}
