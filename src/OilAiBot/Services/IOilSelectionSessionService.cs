using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IOilSelectionSessionService
{
    Task SaveAsync(
        long telegramUserId,
        VehicleDraft draft,
        OilSelectionResult selectionResult,
        CancellationToken cancellationToken);

    Task<OilSelectionSession?> GetAsync(long telegramUserId, CancellationToken cancellationToken);

    Task ClearAsync(long telegramUserId, CancellationToken cancellationToken);
}
