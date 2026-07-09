using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class VehicleDraftService(OilBotDbContext dbContext) : IVehicleDraftService
{
    public async Task<VehicleDraft> GetOrCreateAsync(
        long telegramUserId,
        CancellationToken cancellationToken)
    {
        var draft = await dbContext.VehicleDrafts
            .FirstOrDefaultAsync(
                vehicleDraft => vehicleDraft.TelegramUserId == telegramUserId,
                cancellationToken);

        if (draft is not null)
        {
            return draft;
        }

        var now = DateTimeOffset.UtcNow;
        draft = new VehicleDraft
        {
            TelegramUserId = telegramUserId,
            LastQuestion = DraftQuestionNames.BrandModelYear,
            CreatedAt = now,
            UpdatedAt = now
        };

        dbContext.VehicleDrafts.Add(draft);
        await dbContext.SaveChangesAsync(cancellationToken);

        return draft;
    }

    public async Task<VehicleDraft> UpdateFromParseResultAsync(
        long telegramUserId,
        CarInfoParseResult parseResult,
        CancellationToken cancellationToken)
    {
        var draft = await GetOrCreateAsync(telegramUserId, cancellationToken);

        if (parseResult.Brand is not null)
        {
            draft.Brand = parseResult.Brand;
        }

        if (parseResult.Model is not null)
        {
            draft.Model = parseResult.Model;
        }

        if (parseResult.Year is not null)
        {
            draft.Year = parseResult.Year;
        }

        if (parseResult.Engine is not null)
        {
            draft.Engine = parseResult.Engine;
            draft.EngineUnknown = false;
        }

        if (parseResult.MileageKm is not null)
        {
            draft.MileageKm = parseResult.MileageKm;
        }

        if (parseResult.Usage is not null)
        {
            draft.Usage = parseResult.Usage;
        }

        draft.LastQuestion = GetNextQuestionName(draft);
        draft.UpdatedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        return draft;
    }

    public async Task<VehicleDraft> MarkEngineUnknownAsync(
        long telegramUserId,
        CancellationToken cancellationToken)
    {
        var draft = await GetOrCreateAsync(telegramUserId, cancellationToken);

        draft.Engine = null;
        draft.EngineUnknown = true;
        draft.LastQuestion = GetNextQuestionName(draft);
        draft.UpdatedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);

        return draft;
    }

    public async Task ClearAsync(long telegramUserId, CancellationToken cancellationToken)
    {
        var drafts = await dbContext.VehicleDrafts
            .Where(draft => draft.TelegramUserId == telegramUserId)
            .ToListAsync(cancellationToken);

        if (drafts.Count == 0)
        {
            return;
        }

        dbContext.VehicleDrafts.RemoveRange(drafts);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string GetNextQuestionName(VehicleDraft draft)
    {
        if (draft.Brand is null || draft.Model is null || draft.Year is null)
        {
            return DraftQuestionNames.BrandModelYear;
        }

        if (draft.Engine is null && !draft.EngineUnknown)
        {
            return DraftQuestionNames.Engine;
        }

        if (draft.MileageKm is null)
        {
            return DraftQuestionNames.Mileage;
        }

        if (draft.Usage is null)
        {
            return DraftQuestionNames.Usage;
        }

        return DraftQuestionNames.Complete;
    }
}
