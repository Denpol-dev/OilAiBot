using System.Text.Json.Serialization;

namespace OilAiBot.Models;

public sealed class CarInfoParseResult
{
    [JsonPropertyName("brand")]
    public string? Brand { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("engine")]
    public string? Engine { get; set; }

    [JsonPropertyName("mileageKm")]
    public int? MileageKm { get; set; }

    [JsonPropertyName("usage")]
    public string? Usage { get; set; }

    public string RawModelResponse { get; set; } = string.Empty;
}
