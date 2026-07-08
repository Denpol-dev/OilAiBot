using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class DialogService(
    ICarInfoParser carInfoParser,
    IVehicleDraftService vehicleDraftService,
    IProductImportService productImportService,
    OilBotDbContext dbContext,
    ILogger<DialogService> logger) : IDialogService
{
    private const string StartMessage =
        "Привет! Я бот подбора моторного масла. Напишите марку, модель, год и двигатель, если знаете.";

    private const string OllamaErrorMessage =
        "Сейчас не смог обратиться к локальной ИИ-модели. Проверьте, что Ollama запущена.";

    private const string UnknownEngineMessage =
        "Ничего страшного. Двигатель можно посмотреть в СТС, ПТС, электронном ПТС, по VIN или в старом заказ-наряде. Пока могу сделать предварительный подбор по модели и году, но для точной покупки лучше сверить двигатель.";

    public async Task<string> ProcessUserMessageAsync(
        long telegramUserId,
        string userText,
        CancellationToken cancellationToken)
    {
        var normalizedText = userText.Trim();

        if (normalizedText.Equals("/start", StringComparison.OrdinalIgnoreCase))
        {
            var draft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);
            return HasAnyData(draft) ? BuildSavedDraftStartMessage(draft) : StartMessage;
        }

        if (normalizedText.Equals("/reset", StringComparison.OrdinalIgnoreCase))
        {
            await vehicleDraftService.ClearAsync(telegramUserId, cancellationToken);
            return "Хорошо, начнём заново. Напишите марку, модель и год автомобиля.";
        }

        if (normalizedText.Equals("/import-products", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var importResult = await productImportService.ImportFromSiteScriptAsync(cancellationToken);
                return $"Импорт завершён. Добавлено: {importResult.Imported}, обновлено: {importResult.Updated}, пропущено: {importResult.Skipped}.";
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Product import failed");
                return $"Не удалось импортировать товары: {exception.Message}";
            }
        }

        if (normalizedText.Equals("/products-count", StringComparison.OrdinalIgnoreCase))
        {
            var count = await dbContext.Products.CountAsync(cancellationToken);
            return $"В каталоге сейчас {count} товаров.";
        }

        var currentDraft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);
        var looksLikeNewCarDescription = LooksLikeNewCarDescription(normalizedText);

        if (IsComplete(currentDraft) && looksLikeNewCarDescription)
        {
            await vehicleDraftService.ClearAsync(telegramUserId, cancellationToken);
            currentDraft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);
        }

        if (!looksLikeNewCarDescription)
        {
            var clarificationResponse = await TryProcessClarificationAnswerAsync(
                telegramUserId,
                currentDraft,
                normalizedText,
                cancellationToken);

            if (clarificationResponse is not null)
            {
                return clarificationResponse;
            }
        }

        var parseResult = await carInfoParser.ParseAsync(userText, cancellationToken);

        if (!parseResult.IsSuccess)
        {
            logger.LogWarning(
                "Car info parser failed for user {TelegramUserId}: {ErrorMessage}",
                telegramUserId,
                parseResult.ErrorMessage);

            return OllamaErrorMessage;
        }

        var hasAnyParsedData = HasAnyParsedData(parseResult);
        var updatedDraft = await vehicleDraftService.UpdateFromParseResultAsync(
            telegramUserId,
            parseResult,
            cancellationToken);

        return hasAnyParsedData
            ? BuildNextResponse(updatedDraft)
            : BuildContinuationResponse(updatedDraft);
    }

    private static string BuildSavedDraftStartMessage(VehicleDraft draft)
    {
        return
            "Привет! У меня уже есть сохранённый черновик по вашему автомобилю:\n" +
            $"{FormatNullable(draft.Brand)} {FormatNullable(draft.Model)}, {FormatNullable(draft.Year)} год, двигатель: {FormatNullable(draft.Engine)}, пробег: {FormatMileageForDraft(draft.MileageKm)}, режим: {FormatNullable(draft.Usage)}.\n\n" +
            "Можем продолжить с него. Если хотите начать заново, отправьте /reset.";
    }

    private async Task<string?> TryProcessClarificationAnswerAsync(
        long telegramUserId,
        VehicleDraft draft,
        string normalizedText,
        CancellationToken cancellationToken)
    {
        if (draft.LastQuestion == DraftQuestionNames.Usage
            && TryParseUsage(normalizedText, out var usage))
        {
            var updatedDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                telegramUserId,
                new CarInfoParseResult
                {
                    IsSuccess = true,
                    Usage = usage
                },
                cancellationToken);

            return BuildNextResponse(updatedDraft);
        }

        if (draft.LastQuestion == DraftQuestionNames.Mileage
            && TryParseMileage(normalizedText, out var mileageKm))
        {
            var updatedDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                telegramUserId,
                new CarInfoParseResult
                {
                    IsSuccess = true,
                    MileageKm = mileageKm
                },
                cancellationToken);

            return BuildNextResponse(updatedDraft);
        }

        if (draft.LastQuestion == DraftQuestionNames.Engine)
        {
            if (IsUnknownEngineAnswer(normalizedText))
            {
                await vehicleDraftService.UpdateFromParseResultAsync(
                    telegramUserId,
                    new CarInfoParseResult { IsSuccess = true },
                    cancellationToken);

                return UnknownEngineMessage;
            }

            if (TryParseEngine(normalizedText, out var engine))
            {
                var updatedDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                    telegramUserId,
                    new CarInfoParseResult
                    {
                        IsSuccess = true,
                        Engine = engine
                    },
                    cancellationToken);

                return BuildNextResponse(updatedDraft);
            }
        }

        return null;
    }

    private static string BuildNextResponse(VehicleDraft draft)
    {
        if (draft.Brand is null || draft.Model is null || draft.Year is null)
        {
            return "Пока не хватает данных по автомобилю. Напишите, пожалуйста, марку, модель и год выпуска.";
        }

        if (draft.Engine is null)
        {
            return $"Понял: {draft.Brand} {draft.Model}, {draft.Year} год. Подскажите двигатель, если знаете.";
        }

        if (draft.MileageKm is null)
        {
            return $"Записал двигатель {draft.Engine}. Подскажите примерный пробег.";
        }

        if (draft.Usage is null)
        {
            return $"Записал пробег {draft.MileageKm} км. Ездите в основном город, трасса или смешанно?";
        }

        return $"Данные собраны: {draft.Brand} {draft.Model}, {draft.Year} год, двигатель {draft.Engine}, пробег {draft.MileageKm} км, режим: {draft.Usage}. Следующим шагом я смогу подобрать масло из каталога.";
    }

    private static string BuildContinuationResponse(VehicleDraft draft)
    {
        if (draft.Brand is null || draft.Model is null || draft.Year is null)
        {
            return "Пока не хватает данных по автомобилю. Напишите, пожалуйста, марку, модель и год выпуска.";
        }

        if (draft.Engine is null)
        {
            return $"Понял: {draft.Brand} {draft.Model}, {draft.Year} год. Подскажите двигатель, если знаете.";
        }

        if (draft.MileageKm is null)
        {
            return "Подскажите примерный пробег.";
        }

        if (draft.Usage is null)
        {
            return "Ездите в основном город, трасса или смешанно?";
        }

        return $"Данные уже собраны: {draft.Brand} {draft.Model}, {draft.Year} год, двигатель {draft.Engine}, пробег {draft.MileageKm} км, режим: {draft.Usage}. Следующим шагом я смогу подобрать масло из каталога.";
    }

    private static bool IsUnknownEngineAnswer(string userText)
    {
        return userText.Equals("не знаю", StringComparison.OrdinalIgnoreCase)
            || userText.Equals("хз", StringComparison.OrdinalIgnoreCase)
            || userText.Equals("не понимаю", StringComparison.OrdinalIgnoreCase)
            || userText.Equals("не знаю двигатель", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasAnyData(VehicleDraft draft)
    {
        return draft.Brand is not null
            || draft.Model is not null
            || draft.Year is not null
            || draft.Engine is not null
            || draft.MileageKm is not null
            || draft.Usage is not null;
    }

    private static bool HasAnyParsedData(CarInfoParseResult parseResult)
    {
        return parseResult.Brand is not null
            || parseResult.Model is not null
            || parseResult.Year is not null
            || parseResult.Engine is not null
            || parseResult.MileageKm is not null
            || parseResult.Usage is not null;
    }

    private static bool IsComplete(VehicleDraft draft)
    {
        return draft.Brand is not null
            && draft.Model is not null
            && draft.Year is not null
            && draft.Engine is not null
            && draft.MileageKm is not null
            && draft.Usage is not null;
    }

    private static bool LooksLikeNewCarDescription(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();

        return normalizedText.Contains("у меня", StringComparison.Ordinal)
            || normalizedText.Contains("езжу на", StringComparison.Ordinal)
            || normalizedText.Contains("машина", StringComparison.Ordinal)
            || normalizedText.Contains("авто", StringComparison.Ordinal)
            || normalizedText.Contains("автомобиль", StringComparison.Ordinal)
            || Regex.IsMatch(normalizedText, @"(?<!\d)(?:[0-2]\d|[89]\d)\s*год(?:а)?(?![а-яa-z])", RegexOptions.IgnoreCase)
            || Regex.IsMatch(normalizedText, @"(?<!\d)20\d{2}(?!\d)", RegexOptions.IgnoreCase)
            || ContainsKnownCarWord(normalizedText);
    }

    private static bool ContainsKnownCarWord(string normalizedText)
    {
        string[] knownWords =
        [
            "хендай",
            "hyundai",
            "сантафе",
            "santa",
            "kia",
            "киа",
            "rio",
            "рио",
            "belgee",
            "белджи"
        ];

        return knownWords.Any(word => normalizedText.Contains(word, StringComparison.Ordinal));
    }

    private static string FormatNullable<T>(T? value)
    {
        return value?.ToString() ?? "не указано";
    }

    private static string FormatMileageForDraft(int? mileageKm)
    {
        return mileageKm.HasValue ? $"{mileageKm.Value} км" : "не указано";
    }

    private static bool TryParseUsage(string userText, out string? usage)
    {
        usage = null;
        var normalizedText = userText.Trim().ToLowerInvariant();

        if (normalizedText.Contains("смешан", StringComparison.Ordinal)
            || normalizedText.Contains("город и трасса", StringComparison.Ordinal)
            || normalizedText.Contains("и город и трасса", StringComparison.Ordinal)
            || normalizedText.Contains("50 на 50", StringComparison.Ordinal))
        {
            usage = "смешанно";
            return true;
        }

        if (normalizedText.Contains("город", StringComparison.Ordinal))
        {
            usage = "город";
            return true;
        }

        if (normalizedText.Contains("трасс", StringComparison.Ordinal))
        {
            usage = "трасса";
            return true;
        }

        return false;
    }

    private static bool TryParseMileage(string userText, out int? mileageKm)
    {
        mileageKm = null;
        var normalizedText = userText.Trim().ToLowerInvariant();
        var match = Regex.Match(
            normalizedText,
            @"(?<number>\d+(?:[\s.]\d{3})*|\d+)(?:\s*(?<unit>тысяч[а-я]*|тыс\.?|[кk](?![а-яa-z])))?",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return false;
        }

        var numberText = match.Groups["number"].Value
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal);

        if (!int.TryParse(numberText, out var number))
        {
            return false;
        }

        var hasThousandUnit = match.Groups["unit"].Success;

        if (number < 1000 && hasThousandUnit)
        {
            mileageKm = number * 1000;
            return true;
        }

        if (number >= 1000)
        {
            mileageKm = number;
            return true;
        }

        return false;
    }

    private static bool TryParseEngine(string userText, out string? engine)
    {
        engine = null;
        var normalizedText = userText.Trim().ToLowerInvariant();
        var match = Regex.Match(
            normalizedText,
            @"(?<!\d)(?<value>\d{1,2}(?:[.,]\d)?)(?!\d)\s*(?:литра?|л)?",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return false;
        }

        var value = match.Groups["value"].Value.Replace(',', '.');

        if (!value.Contains('.', StringComparison.Ordinal))
        {
            value += ".0";
        }

        engine = value;
        return true;
    }
}
