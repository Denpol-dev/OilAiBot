using System.Text.RegularExpressions;

namespace OilAiBot.Integrations.Ollama;

public static class OllamaResponseCleaner
{
    private static readonly Regex ThinkBlockRegex = new(
        @"<think\b[^>]*>[\s\S]*?</think\s*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UnclosedThinkBlockRegex = new(
        @"<think\b[^>]*>[\s\S]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ThinkingLineRegex = new(
        @"^\s*thinking(?:\.{3}|…)?(?:\s.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex DoneThinkingLineRegex = new(
        @"^\s*(?:\.{3}|…)?\s*(?:done|finished|end(?:ed)?)\s+thinking\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex BlankLinesRegex = new(
        @"(?:\r?\n){3,}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string? Clean(string? response)
    {
        return CleanWithResult(response).Cleaned;
    }

    public static OllamaResponseCleanResult CleanWithResult(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return new OllamaResponseCleanResult(null, false, response?.Length ?? 0, 0);
        }

        var originalLength = response.Length;
        var hadThinkingArtifacts = ContainsThinkingArtifacts(response);
        var cleaned = ThinkBlockRegex.Replace(response, string.Empty);
        cleaned = UnclosedThinkBlockRegex.Replace(cleaned, string.Empty);
        cleaned = ThinkingLineRegex.Replace(cleaned, string.Empty);
        cleaned = DoneThinkingLineRegex.Replace(cleaned, string.Empty);
        cleaned = BlankLinesRegex.Replace(cleaned, "\n\n").Trim();
        var removedThinkingText = hadThinkingArtifacts
            && !string.Equals(cleaned, response.Trim(), StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return new OllamaResponseCleanResult(null, removedThinkingText, originalLength, 0);
        }

        return new OllamaResponseCleanResult(cleaned, removedThinkingText, originalLength, cleaned.Length);
    }

    public static bool ContainsThinkingArtifacts(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        return response.Contains("<think", StringComparison.OrdinalIgnoreCase)
            || response.Contains("</think", StringComparison.OrdinalIgnoreCase)
            || response.Contains("thinking", StringComparison.OrdinalIgnoreCase)
            || response.Contains("done thinking", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record OllamaResponseCleanResult(
    string? Cleaned,
    bool RemovedThinkingText,
    int OriginalLength,
    int CleanedLength);
