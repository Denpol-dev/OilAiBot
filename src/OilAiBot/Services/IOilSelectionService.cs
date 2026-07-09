using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IOilSelectionService
{
    Task<OilSelectionResult> SelectEngineOilAsync(
        VehicleDraft draft,
        CancellationToken cancellationToken);
}
