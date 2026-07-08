using System.Text.Json.Serialization;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaChatRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    [JsonPropertyName("messages")]
    public IReadOnlyList<OllamaChatMessageDto> Messages { get; set; } = Array.Empty<OllamaChatMessageDto>();

    [JsonPropertyName("options")]
    public OllamaChatOptionsDto? Options { get; set; }
}
