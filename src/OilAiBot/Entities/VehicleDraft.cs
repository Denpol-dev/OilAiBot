namespace OilAiBot.Entities;

public sealed class VehicleDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long TelegramUserId { get; set; }

    public string? Brand { get; set; }

    public string? Model { get; set; }

    public int? Year { get; set; }

    public string? Engine { get; set; }

    public bool EngineUnknown { get; set; }

    public int? MileageKm { get; set; }

    public string? Usage { get; set; }

    public string? LastQuestion { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
