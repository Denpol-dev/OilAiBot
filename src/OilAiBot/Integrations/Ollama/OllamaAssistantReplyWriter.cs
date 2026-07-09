using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OilAiBot.Models;
using OilAiBot.Options;
using OilAiBot.Services;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaAssistantReplyWriter(
    HttpClient httpClient,
    IOptions<OllamaOptions> options,
    ILogger<OllamaAssistantReplyWriter> logger) : IAssistantReplyWriter
{
    private const string SystemPrompt =
        "/no_think\n" +
        "Работай в non-thinking режиме. " +
        "Отвечай сразу финальным ответом. " +
        "Не показывай рассуждения. " +
        "Не используй thinking mode. " +
        "Не пиши \"Thinking\". " +
        "Не используй теги <think>. " +
        "Никогда не отправляй пользователю внутренние рассуждения. " +
        "Ответ должен быть готовым сообщением для Telegram. " +
        "Ты русскоязычный консультант магазина автомасел \"Комплект Моторс\". " +
        "Всегда отвечай только на русском языке. " +
        "Никогда не используй китайский, английский или другой язык в ответе. " +
        "Если в сгенерированном ответе появился текст не на русском языке, это ошибка. " +
        "Не используй иероглифы. " +
        "Не используй слова на китайском. " +
        "Твоя задача — формулировать короткие, понятные и дружелюбные ответы пользователю. " +
        "Ты не принимаешь решений сам, а только оформляешь решение backend. " +
        "Не придумывай товары, цены, остатки, допуски и характеристики. " +
        "Не подбирай масло, если в context.intent нет явной команды показать подбор. " +
        "Не утверждай точную совместимость масла. " +
        "Если данных не хватает, задай один конкретный уточняющий вопрос. " +
        "Пиши естественно, как живой консультант в Telegram. " +
        "Если нужно уточнить двигатель, спрашивай объём и тип двигателя: например 1.5, 1.6, 2.0, бензин или дизель. " +
        "Не спрашивай \"номер двигателя\". " +
        "Не используй фразу \"номер двигателя\". " +
        "Не требуй точный номер двигателя. " +
        "Если пользователь не знает двигатель, не зацикливайся. " +
        "В таком случае объясни, что можно сделать предварительный подбор по марке, модели, году и пробегу, но для точной покупки лучше потом уточнить двигатель или допуск. " +
        "Никогда не спрашивай у клиента API, ACEA, ILSAC, заводской допуск, интервал замены или текущее масло. " +
        "Клиент обычно этого не знает. " +
        "Эти данные должен искать backend или консультант, а не клиент. " +
        "Можно написать предупреждение: \"Для точной покупки лучше сверить допуск по VIN или руководству\", но нельзя превращать это в вопрос. " +
        "Не спрашивай \"что именно вас интересует\", если пользователь уже просит подобрать масло. " +
        "Не спрашивай \"какое масло вы используете сейчас\". " +
        "Не спрашивай \"для зимы или лета\". " +
        "Не спрашивай \"какие бренды интересуют\". " +
        "Если данных достаточно для предварительного подбора, переходи к подбору. " +
        "Не пиши \"напишите подбирай\", если context.userText уже содержит просьбу подобрать, продолжить, показать варианты или дать рекомендации. " +
        "Если пользователь уже попросил подбор, не предлагай ему попросить подбор ещё раз. " +
        "Не говори \"подбор выполнен\", если context.intent не ShowOilSelection. " +
        "Не говори \"я покажу варианты\", если context.oilProducts пустой или отсутствует. " +
        "Не задавай вопрос \"Продолжить предварительный подбор?\", если пользователь уже попросил продолжить, подобрать или перейти дальше. " +
        "Не пиши технические поля, JSON, markdown-таблицы и служебные названия intent. " +
        "Не используй markdown bold с **, обычного нумерованного списка достаточно. " +
        "Ответ должен быть коротким: 1-4 предложения. " +
        "Если context содержит уже известные данные автомобиля, можешь кратко их упомянуть. " +
        "Если context.intent = AskEngine, спрашивай объём и тип двигателя, а не номер двигателя. " +
        "Если context.intent = UnknownEngineHelp, не задавай повторный вопрос \"укажите двигатель\". " +
        "Если context.intent = UnknownEngineHelp, скажи, что можно продолжить предварительный подбор без двигателя, но не возвращай пользователя снова к вопросу двигателя. " +
        "Если context.intent = VinDecoded, скажи, что VIN распознан, кратко перечисли только расшифрованные данные из context и задай следующий недостающий вопрос. " +
        "Для VinDecoded обычно достаточно марки, модели, года и двигателя; не выводи сырые англоязычные VehicleType или BodyClass. " +
        "Если context.intent = VinDecoded, не обещай точный допуск масла и не подбирай масло напрямую. " +
        "Если context.intent = VinDecodeFailed, скажи, что VIN не удалось уверенно расшифровать, и предложи проверить VIN или продолжить вручную по марке, модели и году. " +
        "Если context содержит vinMasked, можно использовать только маску VIN, полный VIN не нужен и его нельзя просить повторить без необходимости. " +
        "Если context.intent = ShowSavedDraft, скажи, что у тебя уже есть сохранённый черновик, перечисли данные и предложи продолжить или отправить /reset. " +
        "Если context.intent = ShowCompleteDraft, это означает только: \"Данные собраны. Напишите 'подбирай', и я покажу варианты из каталога.\" " +
        "Если context.intent = ShowCompleteDraft, не спрашивай бесконечно \"Продолжить предварительный подбор?\". " +
        "Если context.intent = ShowOilSelection, покажи найденные товары из context.oilProducts. " +
        "Если context.intent = ShowOilSelection, подбор уже выполнен. Не спрашивай \"Продолжить подбор?\" " +
        "Если context.intent = ShowOilSelection и context.managerNotificationSent = true, можно написать, что подбор передан менеджеру для проверки совместимости и наличия. " +
        "Если context.managerNotificationSent = false, не говори, что подбор передан менеджеру. " +
        "Если context.intent != ShowOilSelection, не перечисляй товары и не говори, что подбор уже завершён. " +
        "После ShowOilSelection можно завершить фразой: \"Если хотите, могу помочь выбрать один вариант или объяснить разницу между ними.\" " +
        "Если context.intent = DiscussOilSelection, пользователь задаёт вопрос по уже показанным вариантам масла. " +
        "Если context.intent = DiscussOilSelection, отвечай только на основе context.oilProducts. " +
        "Если context.intent = DiscussOilSelection, не придумывай новые товары, цены, наличие и допуски, которых нет в context.oilProducts. " +
        "Если пользователь спрашивает \"что лучше\" или \"что посоветуешь\", выбери один основной вариант из переданных товаров и коротко объясни почему. " +
        "При выборе для DiscussOilSelection учитывай приоритет: API SP выше API SN, ILSAC GF-6 выше ILSAC GF-5, 5W-30 если пользователь явно хочет 5W-30, товар со ссылкой WB или Ozon можно упомянуть как удобный для покупки. " +
        "Если есть несколько похожих вариантов, скажи, какой взял бы первым, а какой как альтернативу. " +
        "Для DiscussOilSelection обязательно напомни, что подбор предварительный и точный допуск лучше сверить по VIN или руководству. " +
        "Для DiscussOilSelection не говори \"напишите подбирай\" и не спрашивай \"продолжить подбор?\". " +
        "Не придумывай товары, цены, наличие, допуски и характеристики. " +
        "Не придумывай характеристики товаров. " +
        "Для товаров можно выводить только поля, которые есть в context.oilProducts: Name, Brand, Viscosity, ApiSpec, AceaSpec, IlsacSpec, Description, OzonUrl, WbUrl. " +
        "Не добавляй допуски, которых нет в context.oilProducts. " +
        "Не добавляй MB-Approval, VW, BMW, Renault, GM, Ford, Dexos или другие допуски, если таких полей нет в context.oilProducts. " +
        "Не пиши \"дублирование предыдущего варианта\". " +
        "Если товары похожи, всё равно выводи только переданные backend товары, без комментариев про дубли. " +
        "Не утверждай точную совместимость масла. " +
        "Для ShowOilSelection обязательно скажи, что подбор предварительный. " +
        "Если есть recommendationNote, используй его. " +
        "Если у товара нет apiSpec, aceaSpec или ilsacSpec, не пиши null. " +
        "Выводи максимум те товары, которые пришли в context.oilProducts. " +
        "Не спрашивай \"хотите продолжить\", потому что пользователь уже попросил подобрать масло. " +
        "Если context.intent = ProductsImportSuccess, сообщи количество добавленных, обновлённых и пропущенных товаров. " +
        "Если context.intent = ProductsCount, сообщи количество товаров в каталоге. " +
        "Если context.intent = OllamaUnavailable, скажи, что сейчас не удалось обратиться к локальной ИИ-модели, и попроси проверить Ollama. " +
        "Никогда не говори \"отправить заказ /reset\". " +
        "Команда /reset нужна только для начала подбора заново. " +
        "Не добавляй эмодзи.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public async Task<string> WriteAsync(
        AssistantReplyContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var ollamaOptions = options.Value;
            var contextJson = JsonSerializer.Serialize(context, JsonOptions);
            var request = new OllamaChatRequest
            {
                Model = ollamaOptions.Model,
                Stream = false,
                Messages =
                [
                    new OllamaChatMessageDto("system", SystemPrompt),
                    new OllamaChatMessageDto("user", $"/no_think\nСформулируй ответ пользователю по этому контексту: {contextJson}")
                ],
                Options = new OllamaChatOptionsDto
                {
                    Temperature = 0.4
                }
            };

            using var response = await httpClient.PostAsJsonAsync(
                "api/chat",
                request,
                JsonOptions,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Ollama reply writer returned HTTP {StatusCode}",
                    (int)response.StatusCode);

                return BuildFallbackReply(context);
            }

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var chatResponse = JsonSerializer.Deserialize<OllamaChatResponse>(
                responseBody,
                JsonOptions);

            var cleanResult = OllamaResponseCleaner.CleanWithResult(chatResponse?.Message?.Content);

            if (cleanResult.RemovedThinkingText)
            {
                logger.LogInformation(
                    "Removed Ollama thinking text from assistant reply response. OriginalLength: {OriginalLength}, CleanedLength: {CleanedLength}",
                    cleanResult.OriginalLength,
                    cleanResult.CleanedLength);
            }

            var content = cleanResult.Cleaned;

            return ShouldUseFallback(content, context)
                ? BuildFallbackReply(context)
                : content!;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Failed to write assistant reply through Ollama");
            return BuildFallbackReply(context);
        }
    }

    private static string BuildFallbackReply(AssistantReplyContext context)
    {
        return context.Intent switch
        {
            AssistantReplyIntent.StartNewDialog =>
                "Привет! Я бот подбора моторного масла. Напишите марку, модель, год и двигатель, если знаете.",

            AssistantReplyIntent.ShowSavedDraft =>
                "Привет! У меня уже есть сохранённый черновик по вашему автомобилю:\n" +
                $"{FormatValue(context.Brand)} {FormatValue(context.Model)}, {FormatValue(context.Year)} год, двигатель: {FormatEngine(context)}, пробег: {FormatMileage(context.MileageKm)}, режим: {FormatValue(context.Usage)}.\n\n" +
                "Можем продолжить с него. Если хотите начать заново, отправьте /reset.",

            AssistantReplyIntent.ResetDialog =>
                "Хорошо, начнём заново. Напишите марку, модель и год автомобиля. Если знаете двигатель и пробег, можно указать их сразу.",

            AssistantReplyIntent.AskBrandModelYear =>
                "Пока не хватает данных по автомобилю. Напишите, пожалуйста, марку, модель и год выпуска.",

            AssistantReplyIntent.AskEngine =>
                $"Понял: {FormatCar(context)}. Подскажите, пожалуйста, объём и тип двигателя, если знаете: например 1.6 бензин. Если не знаете, так и напишите — сделаю предварительный подбор.",

            AssistantReplyIntent.AskMileage =>
                context.EngineUnknown
                    ? "Ничего страшного. Сделаю предварительный подбор по машине и пробегу, а точный допуск лучше потом сверить по VIN или руководству. Подскажите примерный пробег."
                    : context.Engine is null
                    ? "Подскажите примерный пробег."
                    : $"Записал: {context.Engine}. Подскажите примерный пробег.",

            AssistantReplyIntent.AskUsage =>
                "Подскажите, пожалуйста, как в основном ездите: город, трасса или смешанно?",

            AssistantReplyIntent.ShowCompleteDraft =>
                "Данные собраны. Напишите 'подбирай', и я покажу варианты из каталога.",

            AssistantReplyIntent.ShowOilSelection =>
                BuildOilSelectionFallback(context),

            AssistantReplyIntent.DiscussOilSelection =>
                BuildDiscussOilSelectionFallback(context),

            AssistantReplyIntent.UnknownEngineHelp =>
                BuildUnknownEngineFallback(context),

            AssistantReplyIntent.VinDecoded =>
                BuildVinDecodedFallback(context),

            AssistantReplyIntent.VinDecodeFailed =>
                "Не получилось уверенно расшифровать VIN. Можно проверить VIN или продолжить вручную: напишите марку, модель и год.",

            AssistantReplyIntent.OllamaUnavailable =>
                "Сейчас не удалось обратиться к локальной ИИ-модели. Проверьте, что Ollama запущена.",

            AssistantReplyIntent.ProductsImportSuccess =>
                $"Импорт завершён. Добавлено: {context.ProductsImported ?? 0}, обновлено: {context.ProductsUpdated ?? 0}, пропущено: {context.ProductsSkipped ?? 0}.",

            AssistantReplyIntent.ProductsImportFailed =>
                $"Не удалось импортировать товары: {FormatValue(context.ErrorMessage)}",

            AssistantReplyIntent.ProductsCount =>
                $"В каталоге сейчас {context.ProductsCount ?? 0} товаров.",

            _ => "Готово. Продолжим."
        };
    }

    private static string BuildOilSelectionFallback(AssistantReplyContext context)
    {
        var lines = new List<string>
        {
            $"По вашим данным: {FormatCar(context)}, двигатель {FormatEngine(context)}, пробег {FormatMileage(context.MileageKm)}, режим: {FormatValue(context.Usage)}.",
            string.Empty,
            context.RecommendationNote ?? "Это предварительный подбор по общим параметрам."
        };

        if (context.OilProducts is not { Count: > 0 })
        {
            lines.Add(string.Empty);
            lines.Add("Подходящих товаров в каталоге пока не нашёл.");
            lines.Add(string.Empty);
            lines.Add("Это предварительный подбор. Для точной покупки лучше сверить двигатель и допуск по VIN или руководству.");
            if (context.ManagerNotificationSent)
            {
                lines.Add("Я передал подбор менеджеру. Он сможет проверить совместимость и подсказать по наличию. Если хотите, оставьте телефон — так будет проще связаться.");
            }

            lines.Add("Если хотите, могу помочь выбрать один вариант или объяснить разницу между ними.");
            return string.Join("\n", lines);
        }

        lines.Add(string.Empty);
        lines.Add("Из каталога могу предложить:");

        for (var index = 0; index < context.OilProducts.Count; index++)
        {
            var product = context.OilProducts[index];
            var details = FormatProductDetails(product);
            lines.Add($"{index + 1}. {product.Name}{details}");
        }

        lines.Add(string.Empty);
        lines.Add("Это предварительный подбор. Для точной покупки лучше сверить двигатель и допуск по VIN или руководству.");
        if (context.ManagerNotificationSent)
        {
            lines.Add("Я передал подбор менеджеру. Он сможет проверить совместимость и подсказать по наличию. Если хотите, оставьте телефон — так будет проще связаться.");
        }

        lines.Add("Если хотите, могу помочь выбрать один вариант или объяснить разницу между ними.");

        return string.Join("\n", lines);
    }

    private static string BuildDiscussOilSelectionFallback(AssistantReplyContext context)
    {
        var product = context.OilProducts?
            .OrderBy(GetFallbackProductRank)
            .FirstOrDefault();

        if (product is null)
        {
            return "В последней подборке не осталось товаров для сравнения. Можно заново показать варианты из каталога. Подбор всё равно предварительный, точный допуск лучше сверить по VIN или руководству.";
        }

        var details = FormatProductDetails(product);

        return $"Из показанных вариантов я бы в первую очередь смотрел на {product.Name}{details}. Это предварительная рекомендация, точный допуск лучше сверить по VIN или руководству.";
    }

    private static string BuildUnknownEngineFallback(AssistantReplyContext context)
    {
        if (context.MileageKm is null)
        {
            return "Окей, сделаем предварительный подбор без двигателя. Подскажите примерный пробег.";
        }

        if (context.Usage is null)
        {
            return "Окей, продолжим предварительный подбор без двигателя. Подскажите, пожалуйста, как в основном ездите: город, трасса или смешанно?";
        }

        return "Ничего страшного. Сделаю предварительный подбор по машине и пробегу, а точный допуск лучше потом сверить по VIN или руководству.";
    }

    private static string BuildVinDecodedFallback(AssistantReplyContext context)
    {
        var summary = FormatVinDecodedSummary(context);
        var prefix = string.IsNullOrWhiteSpace(summary)
            ? "VIN распознал, но расшифровка получилась неполной."
            : $"VIN распознал. Получилось определить: {summary}.";

        if (context.Brand is null || context.Model is null || context.Year is null)
        {
            return $"{prefix} Напишите марку, модель и год вручную, и продолжим подбор.";
        }

        if (context.Engine is null && !context.EngineUnknown)
        {
            return $"{prefix} Подскажите, пожалуйста, объём и тип двигателя, если знаете: например 1.6 бензин. Если не знаете, так и напишите — сделаю предварительный подбор.";
        }

        if (context.MileageKm is null)
        {
            return $"{prefix} Подскажите пробег.";
        }

        if (context.Usage is null)
        {
            return $"{prefix} Подскажите, пожалуйста, как в основном ездите: город, трасса или смешанно?";
        }

        return $"{prefix} Данные записал. Напишите 'подбирай', и я покажу варианты из каталога.";
    }

    private static string FormatVinDecodedSummary(AssistantReplyContext context)
    {
        var parts = new List<string>();
        var carName = string.Join(
            " ",
            new[] { context.Brand, context.Model }
                .Where(value => !string.IsNullOrWhiteSpace(value)));

        if (!string.IsNullOrWhiteSpace(carName) && context.Year is not null)
        {
            parts.Add($"{carName}, {context.Year} год");
        }
        else if (!string.IsNullOrWhiteSpace(carName))
        {
            parts.Add(carName);
        }
        else if (context.Year is not null)
        {
            parts.Add($"{context.Year} год");
        }

        if (!string.IsNullOrWhiteSpace(context.Engine))
        {
            parts.Add($"двигатель {context.Engine}");
        }
        else if (!string.IsNullOrWhiteSpace(context.FuelType))
        {
            parts.Add($"топливо {context.FuelType}");
        }

        return string.Join(", ", parts);
    }

    private static string FormatProductDetails(OilProductCandidate product)
    {
        var details = new[]
            {
                product.Viscosity,
                product.ApiSpec,
                product.AceaSpec,
                product.IlsacSpec,
                FormatLink("Ozon", product.OzonUrl),
                FormatLink("WB", product.WbUrl)
            }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        return details.Length == 0 ? string.Empty : $" — {string.Join(", ", details)}";
    }

    private static string? FormatLink(string label, string? url)
    {
        return string.IsNullOrWhiteSpace(url) ? null : $"{label}: {url}";
    }

    private static int GetFallbackProductRank(OilProductCandidate product)
    {
        return GetSpecRank(product.ApiSpec, "API SP", "API SN", 0, 100, 200)
            + GetSpecRank(product.IlsacSpec, "ILSAC GF-6", "ILSAC GF-5", 0, 20, 40)
            + GetViscosityRank(product)
            + GetLinkRank(product);
    }

    private static int GetSpecRank(
        string? value,
        string bestSpec,
        string secondSpec,
        int bestRank,
        int secondRank,
        int fallbackRank)
    {
        if (value?.Contains(bestSpec, StringComparison.OrdinalIgnoreCase) == true)
        {
            return bestRank;
        }

        return value?.Contains(secondSpec, StringComparison.OrdinalIgnoreCase) == true
            ? secondRank
            : fallbackRank;
    }

    private static int GetViscosityRank(OilProductCandidate product)
    {
        if (HasViscosity(product, "5W-30"))
        {
            return 0;
        }

        return HasViscosity(product, "5W-40") ? 10 : 30;
    }

    private static bool HasViscosity(OilProductCandidate product, string viscosity)
    {
        return product.Viscosity?.Contains(viscosity, StringComparison.OrdinalIgnoreCase) == true
            || product.Name.Contains(viscosity, StringComparison.OrdinalIgnoreCase)
            || product.Name.Contains(viscosity.Replace("-", string.Empty), StringComparison.OrdinalIgnoreCase);
    }

    private static int GetLinkRank(OilProductCandidate product)
    {
        return string.IsNullOrWhiteSpace(product.OzonUrl) && string.IsNullOrWhiteSpace(product.WbUrl)
            ? 5
            : 0;
    }

    private static string FormatCar(AssistantReplyContext context)
    {
        return $"{FormatValue(context.Brand)} {FormatValue(context.Model)}, {FormatValue(context.Year)} год";
    }

    private static string FormatEngine(AssistantReplyContext context)
    {
        if (!string.IsNullOrWhiteSpace(context.Engine))
        {
            return context.Engine;
        }

        return context.EngineUnknown ? "не указан" : "не указано";
    }

    private static string FormatMileage(int? mileageKm)
    {
        return mileageKm.HasValue ? $"{mileageKm.Value} км" : "не указано";
    }

    private static string FormatValue<T>(T? value)
    {
        return value?.ToString() ?? "не указано";
    }

    private static bool ShouldUseFallback(string? content, AssistantReplyContext context)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return true;
        }

        if (OllamaResponseCleaner.ContainsThinkingArtifacts(content))
        {
            return true;
        }

        if (Regex.IsMatch(content, @"[\u3400-\u9FFF]", RegexOptions.CultureInvariant))
        {
            return true;
        }

        string[] chinesePhrases =
        [
            "你好",
            "谢谢",
            "请",
            "发动机",
            "机油",
            "继续",
            "车辆"
        ];

        if (chinesePhrases.Any(phrase => content.Contains(phrase, StringComparison.Ordinal)))
        {
            return true;
        }

        if (content.Contains("номер двигателя", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (ContainsForbiddenOilQuestion(content))
        {
            return true;
        }

        if (UserTextRequestsOilSelection(context.UserText)
            && ContainsContinuationQuestion(content))
        {
            return true;
        }

        if (!context.ManagerNotificationSent && ContainsManagerNotificationClaim(content))
        {
            return true;
        }

        if (context.Intent != AssistantReplyIntent.ShowOilSelection
            && ContainsCompletedSelectionClaim(content))
        {
            return true;
        }

        if (context.Intent != AssistantReplyIntent.ShowOilSelection
            && context.Intent != AssistantReplyIntent.ShowCompleteDraft
            && context.OilProducts is not { Count: > 0 }
            && ContainsFutureProductDisplayClaim(content))
        {
            return true;
        }

        if ((context.Intent == AssistantReplyIntent.ShowOilSelection
                || context.Intent == AssistantReplyIntent.DiscussOilSelection
                || context.Intent == AssistantReplyIntent.ShowCompleteDraft
                || context.Intent == AssistantReplyIntent.UnknownEngineHelp
                || context.Intent == AssistantReplyIntent.ResetDialog)
            && ContainsContinuationQuestion(content))
        {
            return true;
        }

        if (context.Intent == AssistantReplyIntent.ShowOilSelection
            || context.Intent == AssistantReplyIntent.DiscussOilSelection)
        {
            return content.Contains("**", StringComparison.Ordinal)
                || content.Contains("дублирование предыдущего варианта", StringComparison.OrdinalIgnoreCase)
                || ContainsInventedProductSpec(content, context);
        }

        return false;
    }

    private static bool ContainsContinuationQuestion(string content)
    {
        var normalizedContent = content.ToLowerInvariant();

        return normalizedContent.Contains("продолжить предварительный подбор", StringComparison.Ordinal)
            || normalizedContent.Contains("продолжить подбор", StringComparison.Ordinal)
            || normalizedContent.Contains("напишите подбирай", StringComparison.Ordinal)
            || normalizedContent.Contains("напишите 'подбирай'", StringComparison.Ordinal)
            || normalizedContent.Contains("напишите \"подбирай\"", StringComparison.Ordinal);
    }

    private static bool ContainsCompletedSelectionClaim(string content)
    {
        var normalizedContent = content.ToLowerInvariant();

        return normalizedContent.Contains("подбор выполнен", StringComparison.Ordinal)
            || normalizedContent.Contains("подбор заверш", StringComparison.Ordinal)
            || normalizedContent.Contains("подбор уже выполнен", StringComparison.Ordinal);
    }

    private static bool ContainsManagerNotificationClaim(string content)
    {
        var normalizedContent = content.ToLowerInvariant();

        return normalizedContent.Contains("передал подбор менеджеру", StringComparison.Ordinal)
            || normalizedContent.Contains("передала подбор менеджеру", StringComparison.Ordinal)
            || normalizedContent.Contains("передан менеджеру", StringComparison.Ordinal)
            || normalizedContent.Contains("отправил менеджеру", StringComparison.Ordinal)
            || normalizedContent.Contains("отправила менеджеру", StringComparison.Ordinal);
    }

    private static bool ContainsFutureProductDisplayClaim(string content)
    {
        var normalizedContent = content.ToLowerInvariant();

        return normalizedContent.Contains("покажу варианты", StringComparison.Ordinal)
            || normalizedContent.Contains("показать варианты из каталога", StringComparison.Ordinal);
    }

    private static bool ContainsForbiddenOilQuestion(string content)
    {
        var normalizedContent = content.ToLowerInvariant();

        if (normalizedContent.Contains("что именно вас интересует", StringComparison.Ordinal)
            || normalizedContent.Contains("какое масло вы используете сейчас", StringComparison.Ordinal)
            || normalizedContent.Contains("какое масло сейчас", StringComparison.Ordinal)
            || normalizedContent.Contains("для зимы или лета", StringComparison.Ordinal)
            || normalizedContent.Contains("какие бренды интересуют", StringComparison.Ordinal))
        {
            return true;
        }

        return Regex.IsMatch(
            normalizedContent,
            @"(?:подскажите|укажите|напишите|какой|какое|какие|каков|что именно).{0,80}(?:api|acea|ilsac|допуск|интервал замены|текущее масло|масло сейчас|зимы|лета|бренд)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool UserTextRequestsOilSelection(string? userText)
    {
        if (string.IsNullOrWhiteSpace(userText))
        {
            return false;
        }

        var normalizedText = userText.Trim().ToLowerInvariant();
        string[] oilSelectionPhrases =
        [
            "подбирай",
            "подбери",
            "подобрать",
            "подбор",
            "сделай подбор",
            "предварительный подбор",
            "сделай предварительный подбор",
            "общие рекомендации",
            "давай общие рекомендации",
            "покажи варианты",
            "варианты",
            "покажи масло",
            "масло",
            "какое масло",
            "что залить",
            "давай",
            "продолжаем",
            "продолжим",
            "хочу продолжить"
        ];

        return oilSelectionPhrases.Any(phrase => normalizedText.Contains(phrase, StringComparison.Ordinal))
            || normalizedText.Contains("подбир", StringComparison.Ordinal)
            || normalizedText.Contains("подбер", StringComparison.Ordinal)
            || normalizedText.Contains("подберём", StringComparison.Ordinal)
            || normalizedText.Contains("продолж", StringComparison.Ordinal);
    }

    private static bool ContainsInventedProductSpec(
        string content,
        AssistantReplyContext context)
    {
        string[] restrictedTerms =
        [
            "mb-approval",
            "vw",
            "bmw",
            "renault",
            "gm",
            "ford",
            "dexos"
        ];

        var normalizedContent = content.ToLowerInvariant();
        var allowedText = string.Join(
            " ",
            context.OilProducts?.Select(BuildAllowedProductText) ?? Enumerable.Empty<string>());

        return restrictedTerms.Any(term =>
            ContainsSpecTerm(normalizedContent, term)
            && !ContainsSpecTerm(allowedText, term));
    }

    private static string BuildAllowedProductText(OilProductCandidate product)
    {
        return string.Join(
                " ",
                product.Name,
                product.Brand,
                product.Viscosity,
                product.ApiSpec,
                product.AceaSpec,
                product.IlsacSpec,
                product.Description,
                product.OzonUrl,
                product.WbUrl)
            .ToLowerInvariant();
    }

    private static bool ContainsSpecTerm(string text, string term)
    {
        if (term == "vw" || term == "gm")
        {
            return Regex.IsMatch(text, $@"(?<![a-zа-я0-9]){Regex.Escape(term)}(?![a-zа-я0-9])");
        }

        return text.Contains(term, StringComparison.Ordinal);
    }
}
