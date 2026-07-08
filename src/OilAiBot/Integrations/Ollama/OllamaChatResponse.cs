using System.Text.Json.Serialization;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaChatResponse
{
    [JsonPropertyName("message")]
    public OllamaChatMessageDto? Message { get; set; }
}
