namespace OilAiBot.Models;

public sealed class ProductImportResult
{
    public int Imported { get; set; }

    public int Updated { get; set; }

    public int Skipped { get; set; }
}
