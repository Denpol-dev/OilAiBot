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
        "Ты извлекаешь из сообщения клиента данные автомобиля для подбора масла. " +
        "Отвечай только JSON без пояснений. " +
        "Ключи: brand, model, year, engine, mileageKm, usage. " +
        "Если данных нет, ставь null. " +
        "Не подбирай масло. Не консультируй. Не выдумывай данные.";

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
                    new OllamaChatMessageDto("user", $"Текст клиента: \"{userText}\". Верни JSON.")
                ]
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
                return CreateFailureResult(
                    rawResponseBody,
                    "Failed to deserialize Ollama response");
            }

            var modelResponse = chatResponse?.Message?.Content ?? rawResponseBody;
            var json = ExtractJson(modelResponse);

            if (json is null)
            {
                logger.LogWarning("Ollama response did not contain JSON: {ModelResponse}", modelResponse);
                return CreateFailureResult(
                    modelResponse,
                    "Ollama response did not contain JSON");
            }

            CarInfoDraft? draft;

            try
            {
                draft = JsonSerializer.Deserialize<CarInfoDraft>(json, JsonOptions);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Failed to deserialize JSON returned by Ollama: {Json}", json);
                return CreateFailureResult(
                    modelResponse,
                    "Failed to deserialize Ollama JSON");
            }

            if (draft is null)
            {
                logger.LogWarning("Ollama JSON was empty: {Json}", json);
                return CreateFailureResult(
                    modelResponse,
                    "Failed to deserialize Ollama JSON");
            }

            return new CarInfoParseResult
            {
                IsSuccess = true,
                Brand = draft.Brand,
                Model = draft.Model,
                Year = draft.Year,
                Engine = draft.Engine,
                MileageKm = draft.MileageKm,
                Usage = draft.Usage,
                RawModelResponse = modelResponse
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
}
