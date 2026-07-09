using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IAssistantReplyWriter
{
    Task<string> WriteAsync(
        AssistantReplyContext context,
        CancellationToken cancellationToken);
}
