using System.Text.Encodings.Web;
using System.Text.Json;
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
    private static readonly JsonSerializerOptions ReplyJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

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
            "Parsed car info: Brand={Brand}, Model={Model}, Year={Year}, Engine={Engine}, MileageKm={MileageKm}, Usage={Usage}",
            parseResult.Brand,
            parseResult.Model,
            parseResult.Year,
            parseResult.Engine,
            parseResult.MileageKm,
            parseResult.Usage);

        return BuildParseReply(parseResult);
    }

    private static string BuildParseReply(CarInfoParseResult parseResult)
    {
        var response = new CarInfoDraft
        {
            Brand = parseResult.Brand,
            Model = parseResult.Model,
            Year = parseResult.Year,
            Engine = parseResult.Engine,
            MileageKm = parseResult.MileageKm,
            Usage = parseResult.Usage
        };

        var json = JsonSerializer.Serialize(response, ReplyJsonOptions);
        return $"Распознал данные автомобиля:\n{json}";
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
