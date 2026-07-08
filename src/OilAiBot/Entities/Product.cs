namespace OilAiBot.Entities;

public sealed class Product
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string ExternalId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Brand { get; set; }

    public string? Category { get; set; }

    public string? Description { get; set; }

    public string? ImageUrl { get; set; }

    public string? Sku { get; set; }

    public string? OzonUrl { get; set; }

    public string? WbUrl { get; set; }

    public string? Source { get; set; }

    public string? Viscosity { get; set; }

    public string? ApiSpec { get; set; }

    public string? AceaSpec { get; set; }

    public string? IlsacSpec { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
