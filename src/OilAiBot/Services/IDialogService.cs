namespace OilAiBot.Services;

public interface IDialogService
{
    Task<string> ProcessUserMessageAsync(
        long telegramUserId,
        string userText,
        CancellationToken cancellationToken);
}
