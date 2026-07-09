using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IVehicleDraftService
{
    Task<VehicleDraft> GetOrCreateAsync(long telegramUserId, CancellationToken cancellationToken);

    Task<VehicleDraft> UpdateFromParseResultAsync(
        long telegramUserId,
        CarInfoParseResult parseResult,
        CancellationToken cancellationToken);

    Task<VehicleDraft> MarkEngineUnknownAsync(long telegramUserId, CancellationToken cancellationToken);

    Task ClearAsync(long telegramUserId, CancellationToken cancellationToken);
}
