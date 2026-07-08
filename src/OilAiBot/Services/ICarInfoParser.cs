using OilAiBot.Models;

namespace OilAiBot.Services;

public interface ICarInfoParser
{
    Task<CarInfoParseResult> ParseAsync(string userText, CancellationToken cancellationToken);
}
