using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class OilSelectionSessionService(OilBotDbContext dbContext) : IOilSelectionSessionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public async Task SaveAsync(
        long telegramUserId,
        VehicleDraft draft,
        OilSelectionResult selectionResult,
        CancellationToken cancellationToken)
    {
        var session = await dbContext.OilSelectionSessions
            .FirstOrDefaultAsync(item => item.TelegramUserId == telegramUserId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var productsJson = JsonSerializer.Serialize(selectionResult.Products, JsonOptions);
        var vehicleSummary = BuildVehicleSummary(draft);

        if (session is null)
        {
            session = new OilSelectionSession
            {
                TelegramUserId = telegramUserId,
                VehicleSummary = vehicleSummary,
                RecommendationNote = selectionResult.RecommendationNote,
                ProductsJson = productsJson,
                CreatedAt = now,
                UpdatedAt = now
            };

            dbContext.OilSelectionSessions.Add(session);
        }
        else
        {
            session.VehicleSummary = vehicleSummary;
            session.RecommendationNote = selectionResult.RecommendationNote;
            session.ProductsJson = productsJson;
            session.UpdatedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<OilSelectionSession?> GetAsync(
        long telegramUserId,
        CancellationToken cancellationToken)
    {
        return dbContext.OilSelectionSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.TelegramUserId == telegramUserId, cancellationToken);
    }

    public async Task ClearAsync(long telegramUserId, CancellationToken cancellationToken)
    {
        var session = await dbContext.OilSelectionSessions
            .FirstOrDefaultAsync(item => item.TelegramUserId == telegramUserId, cancellationToken);

        if (session is null)
        {
            return;
        }

        dbContext.OilSelectionSessions.Remove(session);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string BuildVehicleSummary(VehicleDraft draft)
    {
        var engine = !string.IsNullOrWhiteSpace(draft.Engine)
            ? draft.Engine
            : draft.EngineUnknown ? "не указан" : "не указано";
        var mileage = draft.MileageKm.HasValue ? $"{draft.MileageKm.Value} км" : "не указано";
        var usage = string.IsNullOrWhiteSpace(draft.Usage) ? "не указано" : draft.Usage;

        return $"{draft.Brand} {draft.Model}, {draft.Year} год, двигатель {engine}, пробег {mileage}, режим: {usage}";
    }
}
