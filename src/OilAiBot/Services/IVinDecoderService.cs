using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IVinDecoderService
{
    Task<VinDecodeResult> DecodeAsync(string vin, int? modelYear, CancellationToken cancellationToken);
}
