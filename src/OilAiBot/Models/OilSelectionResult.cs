namespace OilAiBot.Models;

public sealed class OilSelectionResult
{
    public List<OilProductCandidate> Products { get; set; } = [];

    public string RecommendationNote { get; set; } = string.Empty;
}
