using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IManagerNotificationService
{
    Task<ManagerLeadNotificationResult> SendOilSelectionLeadAsync(
        ManagerLeadContext context,
        CancellationToken cancellationToken);
}
