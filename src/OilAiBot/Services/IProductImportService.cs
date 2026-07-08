using OilAiBot.Models;

namespace OilAiBot.Services;

public interface IProductImportService
{
    Task<ProductImportResult> ImportFromSiteScriptAsync(CancellationToken cancellationToken);
}
