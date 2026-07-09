namespace OilAiBot.Models;

public sealed class AssistantReplyContext
{
    public string Intent { get; set; } = string.Empty;

    public string? UserText { get; set; }

    public string? FollowUpQuestion { get; set; }

    public string? VehicleSummary { get; set; }

    public string? Brand { get; set; }

    public string? Model { get; set; }

    public int? Year { get; set; }

    public string? Engine { get; set; }

    public bool EngineUnknown { get; set; }

    public int? MileageKm { get; set; }

    public string? Usage { get; set; }

    public string? LastQuestion { get; set; }

    public string? VinMasked { get; set; }

    public string? FuelType { get; set; }

    public string? VehicleType { get; set; }

    public string? BodyClass { get; set; }

    public bool ManagerNotificationSent { get; set; }

    public string? ManagerNotificationError { get; set; }

    public int? ProductsImported { get; set; }

    public int? ProductsUpdated { get; set; }

    public int? ProductsSkipped { get; set; }

    public int? ProductsCount { get; set; }

    public string? ErrorMessage { get; set; }

    public List<OilProductCandidate>? OilProducts { get; set; }

    public string? RecommendationNote { get; set; }
}
