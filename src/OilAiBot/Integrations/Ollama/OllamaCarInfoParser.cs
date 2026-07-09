using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OilAiBot.Models;
using OilAiBot.Options;
using OilAiBot.Services;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaCarInfoParser(
    HttpClient httpClient,
    IOptions<OllamaOptions> options,
    ILogger<OllamaCarInfoParser> logger) : ICarInfoParser
{
    private const string SystemPrompt =
        "/no_think\n" +
        "Работай в non-thinking режиме. " +
        "Не показывай рассуждения. " +
        "Не используй thinking mode. " +
        "Не пиши \"Thinking\". " +
        "Не используй теги <think>. " +
        "Ответ должен быть только валидным JSON. " +
        "Не добавляй текст до JSON или после JSON. " +
        "Ты извлекаешь из сообщения клиента данные автомобиля для подбора масла. " +
        "Отвечай только JSON без пояснений. " +
        "Ключи: brand, model, year, engine, mileageKm, usage. " +
        "Если данных нет, ставь null. " +
        "Если пользователь пишет год двумя цифрами, например \"18 год\", \"18 года\", \"21 год\", \"21 года\", \"25 года\", интерпретируй это как год выпуска автомобиля. " +
        "Двузначные годы от 00 до 29 превращай в 2000-2029. " +
        "Двузначные годы от 80 до 99 превращай в 1980-1999. " +
        "\"21 год\" в фразах типа \"сантафе, 21 год\" означает 2021, а не возраст машины. " +
        "Не вычисляй год выпуска из возраста, если пользователь явно не написал \"машине 5 лет\", \"ей 7 лет\", \"авто 10 лет\". " +
        "Строковые значения brand, model, engine, usage возвращай без лишних пробелов. " +
        "Если сообщение пользователя не содержит новых данных об автомобиле, всё равно верни валидный JSON. " +
        "В этом случае все поля должны быть null. " +
        "Не объясняй, почему данных нет. " +
        "Не пиши текст вне JSON. " +
        "Ответ всегда должен быть JSON с ключами brand, model, year, engine, mileageKm, usage. " +
        "Примеры сообщений без новых данных: \"давай продолжим\", \"что дальше\", \"ок\", \"ага\", \"понял\", \"не знаю\", если из контекста невозможно извлечь конкретное поле. " +
        "Если данных нет, возвращай: {\"brand\":null,\"model\":null,\"year\":null,\"engine\":null,\"mileageKm\":null,\"usage\":null}. " +
        "Не подбирай масло. Не консультируй. Не выдумывай данные. " +
        "Возвращай только JSON.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<CarInfoParseResult> ParseAsync(
        string userText,
        CancellationToken cancellationToken)
    {
        try
        {
            var ollamaOptions = options.Value;
            var request = new OllamaChatRequest
            {
                Model = ollamaOptions.Model,
                Stream = false,
                Messages =
                [
                    new OllamaChatMessageDto("system", SystemPrompt),
                    new OllamaChatMessageDto("user", $"/no_think\nТекст клиента: \"{userText}\". Верни JSON.")
                ],
                Options = new OllamaChatOptionsDto
                {
                    Temperature = 0
                }
            };

            using var response = await httpClient.PostAsJsonAsync(
                "api/chat",
                request,
                JsonOptions,
                cancellationToken);

            var rawResponseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Ollama returned HTTP {StatusCode}: {ResponseBody}",
                    (int)response.StatusCode,
                    rawResponseBody);

                return CreateFailureResult(
                    rawResponseBody,
                    "Ollama returned HTTP status code");
            }

            OllamaChatResponse? chatResponse;

            try
            {
                chatResponse = JsonSerializer.Deserialize<OllamaChatResponse>(
                    rawResponseBody,
                    JsonOptions);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Failed to deserialize Ollama HTTP response envelope");
                return CreateNoDataResult(rawResponseBody);
            }

            var modelResponse = chatResponse?.Message?.Content;
            var cleanResult = OllamaResponseCleaner.CleanWithResult(modelResponse);

            if (cleanResult.RemovedThinkingText)
            {
                logger.LogInformation(
                    "Removed Ollama thinking text from car info parser response. OriginalLength: {OriginalLength}, CleanedLength: {CleanedLength}",
                    cleanResult.OriginalLength,
                    cleanResult.CleanedLength);
            }

            var cleanedModelResponse = cleanResult.Cleaned;

            if (cleanedModelResponse is null)
            {
                return CreateNoDataResult(string.Empty);
            }

            var json = ExtractJson(cleanedModelResponse);

            if (json is null)
            {
                logger.LogWarning(
                    "Ollama response did not contain JSON after cleaning. ResponseLength: {ResponseLength}",
                    cleanedModelResponse.Length);
                return CreateNoDataResult(cleanedModelResponse);
            }

            CarInfoDraft? draft;

            try
            {
                draft = JsonSerializer.Deserialize<CarInfoDraft>(json, JsonOptions);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Failed to deserialize JSON returned by Ollama: {Json}", json);
                return CreateNoDataResult(cleanedModelResponse);
            }

            if (draft is null)
            {
                logger.LogWarning("Ollama JSON was empty: {Json}", json);
                return CreateNoDataResult(cleanedModelResponse);
            }

            return new CarInfoParseResult
            {
                IsSuccess = true,
                Brand = TrimToNull(draft.Brand),
                Model = TrimToNull(draft.Model),
                Year = draft.Year,
                Engine = TrimToNull(draft.Engine),
                MileageKm = draft.MileageKm,
                Usage = TrimToNull(draft.Usage),
                RawModelResponse = cleanedModelResponse
            };
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Failed to parse car info through Ollama");
            return CreateFailureResult(string.Empty, exception.Message);
        }
    }

    internal static string? ExtractJson(string rawModelResponse)
    {
        if (string.IsNullOrWhiteSpace(rawModelResponse))
        {
            return null;
        }

        var text = rawModelResponse.Trim();
        var fencedJsonMatch = Regex.Match(
            text,
            "^```(?:json)?\\s*(?<json>[\\s\\S]*?)\\s*```$",
            RegexOptions.IgnoreCase);

        if (fencedJsonMatch.Success)
        {
            text = fencedJsonMatch.Groups["json"].Value.Trim();
        }

        var jsonStart = text.IndexOf('{');
        var jsonEnd = text.LastIndexOf('}');

        if (jsonStart < 0 || jsonEnd < jsonStart)
        {
            return null;
        }

        return text[jsonStart..(jsonEnd + 1)];
    }

    private static CarInfoParseResult CreateFailureResult(
        string rawModelResponse,
        string errorMessage)
    {
        return new CarInfoParseResult
        {
            IsSuccess = false,
            ErrorMessage = errorMessage,
            RawModelResponse = rawModelResponse
        };
    }

    private static CarInfoParseResult CreateNoDataResult(string rawModelResponse)
    {
        return new CarInfoParseResult
        {
            IsSuccess = true,
            RawModelResponse = rawModelResponse
        };
    }

    private static string? TrimToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
