using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace OilAiBot.Services;

public sealed class TelegramBotWorker(
    ITelegramBotClient botClient,
    IServiceScopeFactory serviceScopeFactory,
    ILogger<TelegramBotWorker> logger) : BackgroundService
{
    private const string UserRole = "User";
    private const string AssistantRole = "Assistant";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var me = await botClient.GetMe(stoppingToken);

        logger.LogInformation("Telegram bot @{BotUsername} is starting", me.Username);

        var receiverOptions = new ReceiverOptions
        {
            AllowedUpdates = new[] { UpdateType.Message }
        };

        botClient.StartReceiving(
            updateHandler: HandleUpdateAsync,
            errorHandler: HandlePollingErrorAsync,
            receiverOptions: receiverOptions,
            cancellationToken: stoppingToken);

        logger.LogInformation("Telegram bot started");

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Telegram bot is stopping");
        }
    }

    private async Task HandleUpdateAsync(
        ITelegramBotClient client,
        Update update,
        CancellationToken cancellationToken)
    {
        if (update.Message is not { Text: { } userText } message)
        {
            return;
        }

        var telegramUserId = message.From?.Id ?? message.Chat.Id;
        var userContext = new TelegramUserContext(
            TelegramUserId: telegramUserId,
            Username: message.From?.Username ?? message.Chat.Username,
            FirstName: message.From?.FirstName ?? message.Chat.FirstName,
            LastName: message.From?.LastName ?? message.Chat.LastName);

        var safeUserTextForLog = SanitizeVinForLog(userText);

        logger.LogInformation(
            "Received Telegram text message from user {TelegramUserId}: {Text}",
            telegramUserId,
            safeUserTextForLog);

        await SaveMessageAsync(telegramUserId, UserRole, safeUserTextForLog, cancellationToken);

        var answerText = await GetAnswerTextAsync(userContext, userText, cancellationToken);

        await client.SendMessage(
            chatId: message.Chat.Id,
            text: answerText,
            cancellationToken: cancellationToken);

        await SaveMessageAsync(telegramUserId, AssistantRole, answerText, cancellationToken);

        logger.LogInformation(
            "Sent Telegram reply to user {TelegramUserId}: {Text}",
            telegramUserId,
            answerText);
    }

    private Task HandlePollingErrorAsync(
        ITelegramBotClient client,
        Exception exception,
        HandleErrorSource source,
        CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Telegram polling error from {Source}", source);
        return Task.CompletedTask;
    }

    private async Task<string> GetAnswerTextAsync(
        TelegramUserContext userContext,
        string userText,
        CancellationToken cancellationToken)
    {
        await using var scope = serviceScopeFactory.CreateAsyncScope();
        var dialogService = scope.ServiceProvider.GetRequiredService<IDialogService>();

        return await dialogService.ProcessUserMessageAsync(
            userContext,
            userText,
            cancellationToken);
    }

    private async Task SaveMessageAsync(
        long telegramUserId,
        string role,
        string text,
        CancellationToken cancellationToken)
    {
        await using var scope = serviceScopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OilBotDbContext>();

        dbContext.BotMessages.Add(new BotMessage
        {
            TelegramUserId = telegramUserId,
            Role = role,
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string SanitizeVinForLog(string text)
    {
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?<![A-Z0-9])(?<candidate>[A-Z0-9][A-Z0-9-]{16,})(?![A-Z0-9])",
            match =>
            {
                var normalizedVin = VinDecoderService.NormalizeVin(match.Groups["candidate"].Value);
                return VinDecoderService.TryValidateVin(normalizedVin, out _)
                    ? VinDecoderService.MaskVin(normalizedVin)
                    : match.Value;
            },
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }
}
