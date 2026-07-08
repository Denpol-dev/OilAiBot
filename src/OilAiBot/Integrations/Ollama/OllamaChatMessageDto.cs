using System.Text.Json.Serialization;

namespace OilAiBot.Integrations.Ollama;

public sealed class OllamaChatMessageDto
{
    public OllamaChatMessageDto()
    {
    }

    public OllamaChatMessageDto(string role, string content)
    {
        Role = role;
        Content = content;
    }

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}
