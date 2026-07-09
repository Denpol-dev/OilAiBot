namespace OilAiBot.Models;

public sealed class ManagerLeadNotificationResult
{
    public bool IsSuccess { get; set; }

    public string? ErrorMessage { get; set; }

    public Guid? LeadId { get; set; }
}
