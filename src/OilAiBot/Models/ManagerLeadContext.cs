using OilAiBot.Entities;

namespace OilAiBot.Models;

public sealed class ManagerLeadContext
{
    public long TelegramUserId { get; set; }

    public string? TelegramUsername { get; set; }

    public string? TelegramFirstName { get; set; }

    public string? TelegramLastName { get; set; }

    public VehicleDraft Draft { get; set; } = null!;

    public OilSelectionResult SelectionResult { get; set; } = null!;

    public string? ClientMessage { get; set; }
}
