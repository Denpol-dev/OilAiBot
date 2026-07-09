using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class DialogService(
    ICarInfoParser carInfoParser,
    IVinDecoderService vinDecoderService,
    IVehicleDraftService vehicleDraftService,
    IProductImportService productImportService,
    IOilSelectionService oilSelectionService,
    IOilSelectionSessionService oilSelectionSessionService,
    IManagerNotificationService managerNotificationService,
    IAssistantReplyWriter assistantReplyWriter,
    OilBotDbContext dbContext,
    ILogger<DialogService> logger) : IDialogService
{
    private const string FastSelectionDefaultUsage = "смешанно";
    private static readonly TimeSpan DuplicateMessageWindow = TimeSpan.FromSeconds(10);
    private static readonly ConcurrentDictionary<long, RecentUserMessage> RecentUserMessages = new();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public Task<string> ProcessUserMessageAsync(
        long telegramUserId,
        string userText,
        CancellationToken cancellationToken)
    {
        return ProcessUserMessageAsync(
            new TelegramUserContext(telegramUserId),
            userText,
            cancellationToken);
    }

    public async Task<string> ProcessUserMessageAsync(
        TelegramUserContext userContext,
        string userText,
        CancellationToken cancellationToken)
    {
        var telegramUserId = userContext.TelegramUserId;
        var normalizedText = userText.Trim();

        if (normalizedText.Equals("/start", StringComparison.OrdinalIgnoreCase))
        {
            var draft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);
            return await WriteReplyAsync(
                HasAnyData(draft)
                    ? CreateReplyContext(AssistantReplyIntent.ShowSavedDraft, userText, draft)
                    : CreateReplyContext(AssistantReplyIntent.StartNewDialog, userText),
                cancellationToken);
        }

        if (normalizedText.Equals("/reset", StringComparison.OrdinalIgnoreCase))
        {
            RecentUserMessages.TryRemove(telegramUserId, out _);
            await vehicleDraftService.ClearAsync(telegramUserId, cancellationToken);
            await oilSelectionSessionService.ClearAsync(telegramUserId, cancellationToken);
            return await WriteReplyAsync(
                CreateReplyContext(AssistantReplyIntent.ResetDialog, userText),
                cancellationToken);
        }

        if (normalizedText.Equals("/import-products", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var importResult = await productImportService.ImportFromSiteScriptAsync(cancellationToken);
                return await WriteReplyAsync(
                    new AssistantReplyContext
                    {
                        Intent = AssistantReplyIntent.ProductsImportSuccess,
                        UserText = userText,
                        ProductsImported = importResult.Imported,
                        ProductsUpdated = importResult.Updated,
                        ProductsSkipped = importResult.Skipped
                    },
                    cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Product import failed");
                return await WriteReplyAsync(
                    new AssistantReplyContext
                    {
                        Intent = AssistantReplyIntent.ProductsImportFailed,
                        UserText = userText,
                        ErrorMessage = exception.Message
                    },
                    cancellationToken);
            }
        }

        if (normalizedText.Equals("/products-count", StringComparison.OrdinalIgnoreCase))
        {
            var count = await dbContext.Products.CountAsync(cancellationToken);
            return await WriteReplyAsync(
                new AssistantReplyContext
                {
                    Intent = AssistantReplyIntent.ProductsCount,
                    UserText = userText,
                    ProductsCount = count
                },
                cancellationToken);
        }

        var currentDraft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);

        if (normalizedText.Equals("/debug-draft", StringComparison.OrdinalIgnoreCase))
        {
            return BuildDebugDraft(currentDraft);
        }

        if (normalizedText.Equals("/select-oil", StringComparison.OrdinalIgnoreCase))
        {
            return await HandleFastOilSelectionRequestAsync(
                userContext,
                currentDraft,
                userText,
                selectionRequested: true,
                cancellationToken);
        }

        if (TryFindVinCandidate(normalizedText) is { } vinCandidate)
        {
            return await HandleVinMessageAsync(
                telegramUserId,
                currentDraft,
                vinCandidate,
                cancellationToken);
        }

        var selectionRequested = WantsOilSelection(normalizedText);
        var lastQuestionBeforeLocalUpdate = currentDraft.LastQuestion;

        if (!selectionRequested
            && IsRecentDuplicateUserMessage(telegramUserId, normalizedText, DateTimeOffset.UtcNow))
        {
            logger.LogInformation(
                "Duplicate Telegram text ignored for user {TelegramUserId} within {DuplicateWindowSeconds} seconds",
                telegramUserId,
                DuplicateMessageWindow.TotalSeconds);

            return await WriteDraftReplyAsync(currentDraft, userText, cancellationToken);
        }

        var looksLikeNewCarDescription = LooksLikeNewCarDescription(normalizedText);

        if (IsComplete(currentDraft) && looksLikeNewCarDescription)
        {
            await vehicleDraftService.ClearAsync(telegramUserId, cancellationToken);
            await oilSelectionSessionService.ClearAsync(telegramUserId, cancellationToken);
            currentDraft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);
        }

        if (!looksLikeNewCarDescription
            && !selectionRequested
            && LooksLikeOilSelectionFollowUp(normalizedText))
        {
            var followUpReply = await TryWriteOilSelectionFollowUpAsync(
                telegramUserId,
                currentDraft,
                userText,
                cancellationToken);

            if (followUpReply is not null)
            {
                return followUpReply;
            }
        }

        var localUpdateApplied = false;
        var markedEngineUnknown = false;

        var localUpdate = await TryApplyLocalUserDataAsync(
            telegramUserId,
            currentDraft,
            normalizedText,
            cancellationToken);

        if (localUpdate is not null)
        {
            currentDraft = localUpdate.Draft;
            localUpdateApplied = true;
            markedEngineUnknown = localUpdate.MarkedEngineUnknown;
        }

        if (ShouldParseWithCarInfoParser(
                normalizedText,
                currentDraft,
                localUpdateApplied,
                lastQuestionBeforeLocalUpdate,
                selectionRequested,
                looksLikeNewCarDescription))
        {
            var parseResult = await carInfoParser.ParseAsync(userText, cancellationToken);

            if (!parseResult.IsSuccess)
            {
                logger.LogWarning(
                    "Car info parser failed for user {TelegramUserId}: {ErrorMessage}",
                    telegramUserId,
                    parseResult.ErrorMessage);

                return await WriteReplyAsync(
                    CreateReplyContext(
                        AssistantReplyIntent.OllamaUnavailable,
                        userText,
                        currentDraft,
                        parseResult.ErrorMessage),
                    cancellationToken);
            }

            currentDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                telegramUserId,
                parseResult,
                cancellationToken);

            if (!HasAnyParsedData(parseResult))
            {
                logger.LogInformation(
                    "No new vehicle data parsed for user {TelegramUserId}; continuing current draft",
                    telegramUserId);
            }
        }

        if (selectionRequested)
        {
            return await HandleFastOilSelectionRequestAsync(
                userContext,
                currentDraft,
                userText,
                selectionRequested: true,
                cancellationToken);
        }

        if (markedEngineUnknown)
        {
            return await WriteDraftReplyAsync(currentDraft, userText, cancellationToken);
        }

        return await WriteDraftReplyAsync(currentDraft, userText, cancellationToken);
    }

    private async Task<LocalDraftUpdate?> TryApplyLocalUserDataAsync(
        long telegramUserId,
        VehicleDraft draft,
        string normalizedText,
        CancellationToken cancellationToken)
    {
        var currentDraft = draft;
        var markedEngineUnknown = false;
        var parseResult = new CarInfoParseResult
        {
            IsSuccess = true
        };

        if (currentDraft.Engine is null
            && !currentDraft.EngineUnknown
            && IsUnknownEngineAnswer(normalizedText))
        {
            currentDraft = await vehicleDraftService.MarkEngineUnknownAsync(
                telegramUserId,
                cancellationToken);
            markedEngineUnknown = true;
        }

        if (currentDraft.Usage is null
            && (currentDraft.LastQuestion == DraftQuestionNames.Usage
                || LooksLikeUsageText(normalizedText))
            && TryParseUsage(normalizedText, out var usage))
        {
            parseResult.Usage = usage;
        }

        if (currentDraft.MileageKm is null
            && (currentDraft.LastQuestion == DraftQuestionNames.Mileage
                || LooksLikeMileageText(normalizedText))
            && TryParseMileage(normalizedText, out var mileageKm))
        {
            parseResult.MileageKm = mileageKm;
        }

        if ((currentDraft.Engine is null || currentDraft.EngineUnknown)
            && (currentDraft.LastQuestion == DraftQuestionNames.Engine
                || HasBrandModelYear(currentDraft)
                || LooksLikeEngineText(normalizedText))
            && TryParseEngine(normalizedText, out var engine))
        {
            parseResult.Engine = engine;
        }

        if (!HasAnyParsedData(parseResult))
        {
            return markedEngineUnknown
                ? new LocalDraftUpdate(currentDraft, MarkedEngineUnknown: true)
                : null;
        }

        currentDraft = await vehicleDraftService.UpdateFromParseResultAsync(
            telegramUserId,
            parseResult,
            cancellationToken);

        return new LocalDraftUpdate(currentDraft, markedEngineUnknown);
    }

    private Task<string> WriteDraftReplyAsync(
        VehicleDraft draft,
        string userText,
        CancellationToken cancellationToken)
    {
        return WriteReplyAsync(
            CreateReplyContext(GetIntentForDraft(draft), userText, draft),
            cancellationToken);
    }

    private async Task<string> WriteOilSelectionReplyAsync(
        TelegramUserContext userContext,
        VehicleDraft draft,
        string userText,
        CancellationToken cancellationToken)
    {
        var selectionResult = await oilSelectionService.SelectEngineOilAsync(draft, cancellationToken);
        await oilSelectionSessionService.SaveAsync(
            userContext.TelegramUserId,
            draft,
            selectionResult,
            cancellationToken);

        var managerNotificationSent = false;
        string? managerNotificationError = null;

        try
        {
            var notificationResult = await managerNotificationService.SendOilSelectionLeadAsync(
                new ManagerLeadContext
                {
                    TelegramUserId = userContext.TelegramUserId,
                    TelegramUsername = userContext.Username,
                    TelegramFirstName = userContext.FirstName,
                    TelegramLastName = userContext.LastName,
                    Draft = draft,
                    SelectionResult = selectionResult,
                    ClientMessage = userText
                },
                cancellationToken);

            managerNotificationSent = notificationResult.IsSuccess && notificationResult.LeadId is not null;

            if (!notificationResult.IsSuccess)
            {
                managerNotificationError = notificationResult.ErrorMessage;
                logger.LogWarning(
                    "Manager notification failed for user {TelegramUserId}: {Error}",
                    userContext.TelegramUserId,
                    notificationResult.ErrorMessage);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            managerNotificationError = exception.Message;
            logger.LogError(
                exception,
                "Unexpected manager notification error for user {TelegramUserId}",
                userContext.TelegramUserId);
        }

        return await WriteReplyAsync(
            CreateReplyContext(
                AssistantReplyIntent.ShowOilSelection,
                userText,
                draft,
                oilProducts: selectionResult.Products,
                recommendationNote: selectionResult.RecommendationNote,
                managerNotificationSent: managerNotificationSent,
                managerNotificationError: managerNotificationError),
            cancellationToken);
    }

    private async Task<string> HandleFastOilSelectionRequestAsync(
        TelegramUserContext userContext,
        VehicleDraft currentDraft,
        string userText,
        bool selectionRequested,
        CancellationToken cancellationToken)
    {
        var telegramUserId = userContext.TelegramUserId;

        if (currentDraft.Brand is null || currentDraft.Model is null || currentDraft.Year is null)
        {
            return await WriteReplyAsync(
                CreateReplyContext(AssistantReplyIntent.AskBrandModelYear, userText, currentDraft),
                cancellationToken);
        }

        if (currentDraft.Engine is null && !currentDraft.EngineUnknown)
        {
            if (!selectionRequested)
            {
                return await WriteReplyAsync(
                    CreateReplyContext(AssistantReplyIntent.AskEngine, userText, currentDraft),
                    cancellationToken);
            }

            currentDraft = await vehicleDraftService.MarkEngineUnknownAsync(
                telegramUserId,
                cancellationToken);
        }

        if (currentDraft.MileageKm is null && !selectionRequested)
        {
            return await WriteReplyAsync(
                CreateReplyContext(AssistantReplyIntent.AskMileage, userText, currentDraft),
                cancellationToken);
        }

        if (currentDraft.Usage is null && selectionRequested)
        {
            currentDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                telegramUserId,
                new CarInfoParseResult
                {
                    IsSuccess = true,
                    Usage = FastSelectionDefaultUsage
                },
                cancellationToken);
        }

        if (!IsReadyForFastOilSelection(currentDraft, selectionRequested))
        {
            return await WriteDraftReplyAsync(currentDraft, userText, cancellationToken);
        }

        return await WriteOilSelectionReplyAsync(
            userContext,
            currentDraft,
            userText,
            cancellationToken);
    }

    private async Task<string> HandleVinMessageAsync(
        long telegramUserId,
        VehicleDraft currentDraft,
        VinMessageCandidate vinCandidate,
        CancellationToken cancellationToken)
    {
        if (!VinDecoderService.TryValidateVin(vinCandidate.Vin, out var validationError))
        {
            logger.LogInformation(
                "Invalid VIN message ignored before provider call. User={TelegramUserId}, VinMasked={VinMasked}, Error={Error}",
                telegramUserId,
                vinCandidate.VinMasked,
                validationError);

            return await WriteReplyAsync(
                CreateReplyContext(
                    AssistantReplyIntent.VinDecodeFailed,
                    userText: null,
                    draft: currentDraft,
                    errorMessage: validationError,
                    vinMasked: vinCandidate.VinMasked),
                cancellationToken);
        }

        logger.LogInformation(
            "Clearing existing vehicle draft and oil selection session because a new valid VIN was received. User={TelegramUserId}, VinMasked={VinMasked}, HadDraftData={HadDraftData}, ModelYearFromMessage={ModelYearFromMessage}",
            telegramUserId,
            vinCandidate.VinMasked,
            HasAnyData(currentDraft),
            vinCandidate.ModelYear);

        await vehicleDraftService.ClearAsync(telegramUserId, cancellationToken);
        await oilSelectionSessionService.ClearAsync(telegramUserId, cancellationToken);

        currentDraft = await vehicleDraftService.GetOrCreateAsync(telegramUserId, cancellationToken);

        var decodeResult = await vinDecoderService.DecodeAsync(
            vinCandidate.Vin,
            vinCandidate.ModelYear,
            cancellationToken);
        var vinMasked = decodeResult.VinMasked ?? vinCandidate.VinMasked;

        if (!decodeResult.IsSuccess)
        {
            logger.LogInformation(
                "VIN decode failed for user {TelegramUserId}. VinMasked={VinMasked}, Error={Error}",
                telegramUserId,
                vinMasked,
                decodeResult.ErrorMessage);

            return await WriteReplyAsync(
                CreateReplyContext(
                    AssistantReplyIntent.VinDecodeFailed,
                    userText: null,
                    draft: currentDraft,
                    errorMessage: decodeResult.ErrorMessage,
                    vinMasked: vinMasked),
                cancellationToken);
        }

        logger.LogInformation(
            "VIN decoded vehicle for new draft. User={TelegramUserId}, VinMasked={VinMasked}, Brand={Brand}, Model={Model}, Year={Year}, HasEngine={HasEngine}, FuelType={FuelType}, VehicleType={VehicleType}, BodyClass={BodyClass}",
            telegramUserId,
            vinMasked,
            decodeResult.Brand,
            decodeResult.Model,
            decodeResult.Year,
            decodeResult.Engine is not null,
            decodeResult.FuelType,
            decodeResult.VehicleType,
            decodeResult.BodyClass);

        var parseResult = new CarInfoParseResult
        {
            IsSuccess = true,
            Brand = decodeResult.Brand,
            Model = decodeResult.Model,
            Year = decodeResult.Year,
            Engine = decodeResult.Engine
        };

        if (HasAnyParsedData(parseResult))
        {
            currentDraft = await vehicleDraftService.UpdateFromParseResultAsync(
                telegramUserId,
                parseResult,
                cancellationToken);
        }

        logger.LogInformation(
            "New vehicle draft after VIN apply. User={TelegramUserId}, VinMasked={VinMasked}, DraftId={DraftId}, Brand={Brand}, Model={Model}, Year={Year}, Engine={Engine}, EngineUnknown={EngineUnknown}, MileageKnown={MileageKnown}, UsageKnown={UsageKnown}, LastQuestion={LastQuestion}",
            telegramUserId,
            vinMasked,
            currentDraft.Id,
            currentDraft.Brand,
            currentDraft.Model,
            currentDraft.Year,
            currentDraft.Engine,
            currentDraft.EngineUnknown,
            currentDraft.MileageKm is not null,
            currentDraft.Usage is not null,
            currentDraft.LastQuestion);

        return await WriteReplyAsync(
            CreateReplyContext(
                AssistantReplyIntent.VinDecoded,
                userText: null,
                draft: currentDraft,
                vinMasked: vinMasked,
                fuelType: decodeResult.FuelType,
                vehicleType: decodeResult.VehicleType,
                bodyClass: decodeResult.BodyClass),
            cancellationToken);
    }

    private async Task<string?> TryWriteOilSelectionFollowUpAsync(
        long telegramUserId,
        VehicleDraft draft,
        string userText,
        CancellationToken cancellationToken)
    {
        var session = await oilSelectionSessionService.GetAsync(telegramUserId, cancellationToken);

        if (session is null)
        {
            return null;
        }

        List<OilProductCandidate> products;

        try
        {
            products = JsonSerializer.Deserialize<List<OilProductCandidate>>(
                    session.ProductsJson,
                    JsonOptions)
                ?? [];
        }
        catch (JsonException exception)
        {
            logger.LogWarning(
                exception,
                "Failed to deserialize oil selection session for user {TelegramUserId}",
                telegramUserId);
            products = [];
        }

        return await WriteReplyAsync(
            CreateReplyContext(
                AssistantReplyIntent.DiscussOilSelection,
                userText,
                draft,
                oilProducts: products,
                recommendationNote: session.RecommendationNote,
                vehicleSummary: session.VehicleSummary,
                followUpQuestion: userText),
            cancellationToken);
    }

    private Task<string> WriteReplyAsync(
        AssistantReplyContext context,
        CancellationToken cancellationToken)
    {
        return assistantReplyWriter.WriteAsync(context, cancellationToken);
    }

    private static string GetIntentForDraft(VehicleDraft draft)
    {
        if (draft.Brand is null || draft.Model is null || draft.Year is null)
        {
            return AssistantReplyIntent.AskBrandModelYear;
        }

        if (draft.Engine is null && !draft.EngineUnknown)
        {
            return AssistantReplyIntent.AskEngine;
        }

        if (draft.MileageKm is null)
        {
            return AssistantReplyIntent.AskMileage;
        }

        return AssistantReplyIntent.ShowCompleteDraft;
    }

    private static AssistantReplyContext CreateReplyContext(
        string intent,
        string? userText,
        VehicleDraft? draft = null,
        string? errorMessage = null,
        List<OilProductCandidate>? oilProducts = null,
        string? recommendationNote = null,
        string? vehicleSummary = null,
        string? followUpQuestion = null,
        string? vinMasked = null,
        string? fuelType = null,
        string? vehicleType = null,
        string? bodyClass = null,
        bool managerNotificationSent = false,
        string? managerNotificationError = null)
    {
        return new AssistantReplyContext
        {
            Intent = intent,
            UserText = userText,
            FollowUpQuestion = followUpQuestion,
            VehicleSummary = vehicleSummary,
            Brand = draft?.Brand,
            Model = draft?.Model,
            Year = draft?.Year,
            Engine = draft?.Engine,
            EngineUnknown = draft?.EngineUnknown ?? false,
            MileageKm = draft?.MileageKm,
            Usage = draft?.Usage,
            LastQuestion = draft?.LastQuestion,
            VinMasked = vinMasked,
            FuelType = fuelType,
            VehicleType = vehicleType,
            BodyClass = bodyClass,
            ManagerNotificationSent = managerNotificationSent,
            ManagerNotificationError = managerNotificationError,
            ErrorMessage = errorMessage,
            OilProducts = oilProducts,
            RecommendationNote = recommendationNote
        };
    }

    private static bool IsUnknownEngineAnswer(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();
        string[] exactUnknownAnswers =
        [
            "не знаю",
            "не понимаю",
            "хз",
            "не уверен",
            "не помню",
            "не знаю такого"
        ];
        string[] unknownEnginePhrases =
        [
            "не знаю двигатель",
            "не знаю номер двигателя",
            "номер двигателя не знаю",
            "не знаю какой двигатель",
            "я не знаю двигатель",
            "я не знаю какой двигатель",
            "не знаю какой у меня двигатель",
            "не знаю двигатель какой",
            "двигатель не знаю",
            "не знаю движок",
            "не знаю какой движок",
            "давай общие рекомендации",
            "общие рекомендации",
            "сделай общие рекомендации"
        ];

        return exactUnknownAnswers.Contains(normalizedText, StringComparer.Ordinal)
            || unknownEnginePhrases.Any(phrase => normalizedText.Contains(phrase, StringComparison.Ordinal));
    }

    private static bool HasAnyData(VehicleDraft draft)
    {
        return draft.Brand is not null
            || draft.Model is not null
            || draft.Year is not null
            || draft.Engine is not null
            || draft.EngineUnknown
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
            && (draft.Engine is not null || draft.EngineUnknown)
            && draft.MileageKm is not null;
    }

    private static bool HasBrandModelYear(VehicleDraft draft)
    {
        return draft.Brand is not null
            && draft.Model is not null
            && draft.Year is not null;
    }

    private static VinMessageCandidate? TryFindVinCandidate(string userText)
    {
        if (string.IsNullOrWhiteSpace(userText))
        {
            return null;
        }

        var mentionsVin = Regex.IsMatch(userText, @"(?<![a-zа-я])(?:vin|вин)(?![a-zа-я])", RegexOptions.IgnoreCase);
        var textWithoutVinLabel = Regex.Replace(
            userText,
            @"(?<![a-zа-я])(?:vin|вин)(?![a-zа-я])[:\s-]*",
            " ",
            RegexOptions.IgnoreCase);

        var candidates = new List<string>();
        foreach (Match match in Regex.Matches(
                     textWithoutVinLabel.ToUpperInvariant(),
                     @"(?<![A-Z0-9])(?<candidate>[A-Z0-9][A-Z0-9-]{16,})(?![A-Z0-9])",
                     RegexOptions.CultureInvariant))
        {
            candidates.Add(match.Groups["candidate"].Value);
        }

        var compactText = VinDecoderService.NormalizeVin(textWithoutVinLabel);
        if (mentionsVin && compactText.Length > 17)
        {
            candidates.AddRange(FindValidVinWindows(compactText));
        }

        if (compactText.Length == 17 || (mentionsVin && compactText.Length is >= 10 and <= 35))
        {
            candidates.Add(compactText);
        }

        foreach (var normalizedCandidate in candidates
                     .Select(VinDecoderService.NormalizeVin)
                     .Where(candidate => candidate.Length == 17 || mentionsVin)
                     .Distinct(StringComparer.Ordinal))
        {
            return new VinMessageCandidate(
                normalizedCandidate,
                VinDecoderService.MaskVin(normalizedCandidate),
                TryParseExplicitModelYearFromVinMessage(userText, normalizedCandidate));
        }

        return null;
    }

    private static int? TryParseExplicitModelYearFromVinMessage(string userText, string normalizedVin)
    {
        var messageWithoutVinLabel = Regex.Replace(
            userText,
            @"(?<![a-zа-я])(?:vin|вин)(?![a-zа-я])",
            " ",
            RegexOptions.IgnoreCase);

        var compactMessage = VinDecoderService.NormalizeVin(messageWithoutVinLabel);
        var compactMessageWithoutVin = compactMessage.Replace(normalizedVin, string.Empty, StringComparison.OrdinalIgnoreCase);

        return TryParseModelYearFromCompactText(compactMessageWithoutVin);
    }

    private static int? TryParseModelYearFromCompactText(string compactText)
    {
        var match = Regex.Match(
            compactText,
            @"(?<!\d)(?<year>(?:19[8-9]\d|20[0-3]\d))(?!\d)",
            RegexOptions.CultureInvariant);

        if (!match.Success)
        {
            return null;
        }

        return int.TryParse(match.Groups["year"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var modelYear)
            ? modelYear
            : null;
    }

    private static IEnumerable<string> FindValidVinWindows(string compactText)
    {
        return Enumerable.Range(0, compactText.Length - 16)
            .Select(index => new
            {
                Vin = compactText.Substring(index, 17),
                RemainingText = compactText.Remove(index, 17)
            })
            .Where(candidate => VinDecoderService.TryValidateVin(candidate.Vin, out _))
            .OrderByDescending(candidate => TryParseModelYearFromCompactText(candidate.RemainingText) is not null)
            .Select(candidate => candidate.Vin);
    }

    private static bool IsReadyForFastOilSelection(VehicleDraft draft, bool selectionRequested)
    {
        return HasBrandModelYear(draft)
            && (draft.Engine is not null || draft.EngineUnknown || selectionRequested);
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

    private static bool WantsOilSelection(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();
        string[] oilSelectionPhrases =
        [
            "подбирай",
            "подбери",
            "подобрать",
            "подбор",
            "сделай подбор",
            "давай подбирай",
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
            "продолжай",
            "продолжаем",
            "продолжим",
            "хочу продолжить",
            "советуй",
            "посоветуй"
        ];

        return oilSelectionPhrases.Any(phrase => normalizedText.Contains(phrase, StringComparison.Ordinal))
            || normalizedText.Contains("подбир", StringComparison.Ordinal)
            || normalizedText.Contains("подбер", StringComparison.Ordinal)
            || normalizedText.Contains("подберём", StringComparison.Ordinal)
            || normalizedText.Contains("продолж", StringComparison.Ordinal);
    }

    private static bool ShouldParseWithCarInfoParser(
        string normalizedText,
        VehicleDraft draft,
        bool localUpdateApplied,
        string? lastQuestionBeforeLocalUpdate,
        bool selectionRequested,
        bool looksLikeNewCarDescription)
    {
        if (lastQuestionBeforeLocalUpdate == DraftQuestionNames.Engine)
        {
            return false;
        }

        if (selectionRequested
            && !looksLikeNewCarDescription
            && !LooksLikeEngineText(normalizedText)
            && !LooksLikeMileageText(normalizedText)
            && !LooksLikeUsageText(normalizedText)
            && !IsUnknownEngineAnswer(normalizedText))
        {
            return false;
        }

        if (localUpdateApplied && !looksLikeNewCarDescription)
        {
            return false;
        }

        return true;
    }

    private static bool LooksLikeOilSelectionFollowUp(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();

        return normalizedText.Contains("что посоветуешь", StringComparison.Ordinal)
            || normalizedText.Contains("посоветуй", StringComparison.Ordinal)
            || normalizedText.Contains("что лучше", StringComparison.Ordinal)
            || normalizedText.Contains("какой лучше", StringComparison.Ordinal)
            || normalizedText.Contains("какое лучше", StringComparison.Ordinal)
            || normalizedText.Contains("какой взять", StringComparison.Ordinal)
            || normalizedText.Contains("какое взять", StringComparison.Ordinal)
            || normalizedText.Contains("что выбрать", StringComparison.Ordinal)
            || normalizedText.Contains("какое выбрать", StringComparison.Ordinal)
            || normalizedText.Contains("мне 5w", StringComparison.Ordinal)
            || normalizedText.Contains("хочу 5w", StringComparison.Ordinal)
            || normalizedText.Contains("залить", StringComparison.Ordinal)
            || normalizedText.Contains("из этого", StringComparison.Ordinal)
            || normalizedText.Contains("из этих", StringComparison.Ordinal)
            || normalizedText.Contains("вариант", StringComparison.Ordinal)
            || normalizedText.Contains("варианты", StringComparison.Ordinal)
            || normalizedText.Contains("лучшее", StringComparison.Ordinal)
            || normalizedText.Contains("оптимальное", StringComparison.Ordinal)
            || Regex.IsMatch(normalizedText, @"(?<!\w)5w[\s-]?(?:30|40)(?!\w)", RegexOptions.IgnoreCase);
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

    private static string BuildDebugDraft(VehicleDraft draft)
    {
        return "VehicleDraft\n" +
            $"Brand: {FormatNullable(draft.Brand)}\n" +
            $"Model: {FormatNullable(draft.Model)}\n" +
            $"Year: {FormatNullable(draft.Year)}\n" +
            $"Engine: {FormatNullable(draft.Engine)}\n" +
            $"EngineUnknown: {draft.EngineUnknown}\n" +
            $"MileageKm: {FormatNullable(draft.MileageKm)}\n" +
            $"Usage: {FormatNullable(draft.Usage)}\n" +
            $"LastQuestion: {FormatNullable(draft.LastQuestion)}";
    }

    private static bool LooksLikeUsageText(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();

        return normalizedText.Contains("город", StringComparison.Ordinal)
            || normalizedText.Contains("трасс", StringComparison.Ordinal)
            || normalizedText.Contains("смешан", StringComparison.Ordinal);
    }

    private static bool LooksLikeMileageText(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();

        return normalizedText.Contains("пробег", StringComparison.Ordinal)
            || normalizedText.Contains("км", StringComparison.Ordinal)
            || normalizedText.Contains("тыс", StringComparison.Ordinal)
            || Regex.IsMatch(normalizedText, @"(?<![а-яa-z])\d+\s*[кk](?![а-яa-z])", RegexOptions.IgnoreCase);
    }

    private static bool LooksLikeEngineText(string userText)
    {
        var normalizedText = userText.Trim().ToLowerInvariant();

        return normalizedText.Contains("двиг", StringComparison.Ordinal)
            || normalizedText.Contains("бенз", StringComparison.Ordinal)
            || normalizedText.Contains("дизел", StringComparison.Ordinal)
            || normalizedText.Contains("дизель", StringComparison.Ordinal)
            || normalizedText.Contains("дилз", StringComparison.Ordinal)
            || normalizedText.Contains("турбо", StringComparison.Ordinal)
            || normalizedText.Contains("турбин", StringComparison.Ordinal)
            || Regex.IsMatch(
                normalizedText,
                @"(?<![\d\w])\d{1,2}(?:[.,]\d)?(?:\s*(?:литра?|л))?(?![\d\w])",
                RegexOptions.IgnoreCase);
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
        var normalizedText = userText.Trim().ToLowerInvariant().Replace('ё', 'е');
        var engineType = ParseEngineType(normalizedText);
        var hasTurbo = HasTurbo(normalizedText);
        var match = Regex.Match(
            normalizedText,
            @"(?<![\d\w])(?<value>\d{1,2}(?:[.,]\d)?)(?:\s*(?:литра?|л))?(?![\d\w])",
            RegexOptions.IgnoreCase);
        string? volume = null;

        if (match.Success)
        {
            var value = match.Groups["value"].Value.Replace(',', '.');

            if (decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var numericValue)
                && numericValue is >= 0.6m and <= 8.5m)
            {
                if (!value.Contains('.', StringComparison.Ordinal))
                {
                    value += ".0";
                }

                volume = value;
            }
        }

        if (volume is null && engineType is null && !hasTurbo)
        {
            return false;
        }

        engine = string.Join(
            " ",
            new[] { volume, engineType, hasTurbo ? "турбо" : null }
                .Where(value => !string.IsNullOrWhiteSpace(value)));

        return true;
    }

    private static string? ParseEngineType(string normalizedText)
    {
        if (normalizedText.Contains("бенз", StringComparison.Ordinal))
        {
            return "бензин";
        }

        if (normalizedText.Contains("дизел", StringComparison.Ordinal)
            || normalizedText.Contains("дизель", StringComparison.Ordinal)
            || normalizedText.Contains("диз", StringComparison.Ordinal)
            || normalizedText.Contains("дилз", StringComparison.Ordinal))
        {
            return "дизель";
        }

        return null;
    }

    private static bool HasTurbo(string normalizedText)
    {
        return normalizedText.Contains("турбо", StringComparison.Ordinal)
            || normalizedText.Contains("турбин", StringComparison.Ordinal);
    }

    private static bool IsRecentDuplicateUserMessage(
        long telegramUserId,
        string userText,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(userText) || userText.StartsWith("/", StringComparison.Ordinal))
        {
            return false;
        }

        var messageKey = NormalizeDuplicateMessage(userText);

        if (RecentUserMessages.TryGetValue(telegramUserId, out var previousMessage)
            && previousMessage.Text == messageKey
            && now - previousMessage.ReceivedAt <= DuplicateMessageWindow)
        {
            RecentUserMessages[telegramUserId] = new RecentUserMessage(messageKey, now);
            return true;
        }

        RecentUserMessages[telegramUserId] = new RecentUserMessage(messageKey, now);
        return false;
    }

    private static string NormalizeDuplicateMessage(string userText)
    {
        return Regex.Replace(userText.Trim().ToLowerInvariant(), @"\s+", " ");
    }

    private sealed record VinMessageCandidate(string Vin, string VinMasked, int? ModelYear);

    private sealed record LocalDraftUpdate(VehicleDraft Draft, bool MarkedEngineUnknown);

    private sealed record RecentUserMessage(string Text, DateTimeOffset ReceivedAt);
}
