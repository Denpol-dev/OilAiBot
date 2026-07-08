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
    ICarInfoParser carInfoParser,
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

        logger.LogInformation(
            "Received Telegram text message from user {TelegramUserId}: {Text}",
            telegramUserId,
            userText);

        await SaveMessageAsync(telegramUserId, UserRole, userText, cancellationToken);

        var answerText = await GetAnswerTextAsync(userText, cancellationToken);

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

    private async Task<string> GetAnswerTextAsync(string userText, CancellationToken cancellationToken)
    {
        if (userText.Trim().Equals("/start", StringComparison.OrdinalIgnoreCase))
        {
            return "Привет! Я бот подбора моторного масла. Напишите марку, модель, год и двигатель, если знаете.";
        }

        var parseResult = await carInfoParser.ParseAsync(userText, cancellationToken);

        logger.LogInformation(
            "Parsed car info: IsSuccess={IsSuccess}, Brand={Brand}, Model={Model}, Year={Year}, Engine={Engine}, MileageKm={MileageKm}, Usage={Usage}, ErrorMessage={ErrorMessage}",
            parseResult.IsSuccess,
            parseResult.Brand,
            parseResult.Model,
            parseResult.Year,
            parseResult.Engine,
            parseResult.MileageKm,
            parseResult.Usage,
            parseResult.ErrorMessage);

        return BuildParseReply(parseResult);
    }

    private static string BuildParseReply(CarInfoParseResult parseResult)
    {
        if (!parseResult.IsSuccess)
        {
            return "Сейчас не смог обратиться к локальной ИИ-модели или разобрать её ответ. Проверьте, что Ollama запущена.";
        }

        if (parseResult.Brand is null
            && parseResult.Model is null
            && parseResult.Year is null
            && parseResult.Engine is null
            && parseResult.MileageKm is null
            && parseResult.Usage is null)
        {
            return "Пока не смог уверенно распознать автомобиль. Напишите, пожалуйста, марку, модель и год чуть точнее.";
        }

        return
            "Я понял так:\n" +
            $"Марка: {FormatValue(parseResult.Brand)}\n" +
            $"Модель: {FormatValue(parseResult.Model)}\n" +
            $"Год: {FormatValue(parseResult.Year)}\n" +
            $"Двигатель: {FormatValue(parseResult.Engine)}\n" +
            $"Пробег: {FormatMileage(parseResult.MileageKm)}\n" +
            $"Режим: {FormatValue(parseResult.Usage)}\n\n" +
            "Пока это только тест распознавания.";
    }

    private static string FormatMileage(int? mileageKm)
    {
        return mileageKm.HasValue ? $"{mileageKm.Value} км" : "не распознано";
    }

    private static string FormatValue<T>(T? value)
    {
        return value?.ToString() ?? "не распознано";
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
}
