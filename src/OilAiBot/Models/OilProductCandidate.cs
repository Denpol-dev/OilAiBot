namespace OilAiBot.Models;

public sealed class OilProductCandidate
{
    public string Name { get; set; } = string.Empty;

    public string? Brand { get; set; }

    public string? Viscosity { get; set; }

    public string? ApiSpec { get; set; }

    public string? AceaSpec { get; set; }

    public string? IlsacSpec { get; set; }

    public string? Description { get; set; }

    public string? OzonUrl { get; set; }

    public string? WbUrl { get; set; }
}
