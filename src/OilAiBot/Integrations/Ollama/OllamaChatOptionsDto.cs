using System.Text.Json.Serialization;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaChatOptionsDto
{
    [JsonPropertyName("temperature")]
    public double Temperature { get; set; }
}
