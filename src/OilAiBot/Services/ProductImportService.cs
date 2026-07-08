using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class ProductImportService(
    HttpClient httpClient,
    OilBotDbContext dbContext,
    ILogger<ProductImportService> logger) : IProductImportService
{
    private const string ScriptUrl = "https://theartpoluryt-del.github.io/komplekt-motors/script.js";

    private static readonly JsonDocumentOptions JsonDocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly IReadOnlyDictionary<string, string> ProductSources =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["products"] = "site-products",
            ["ozonCatalogProducts"] = "ozon",
            ["priceListCatalogProducts"] = "price-list",
            ["wbCatalogProducts"] = "wildberries"
        };

    public async Task<ProductImportResult> ImportFromSiteScriptAsync(CancellationToken cancellationToken)
    {
        string script;

        try
        {
            script = await httpClient.GetStringAsync(ScriptUrl, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                "Не удалось скачать script.js сайта Комплект Моторс.",
                exception);
        }

        var result = new ProductImportResult();
        var productsByExternalId = await dbContext.Products
            .ToDictionaryAsync(product => product.ExternalId, cancellationToken);

        foreach (var (arrayName, source) in ProductSources)
        {
            var arrayLiteral = ExtractAssignedArray(script, arrayName);

            if (arrayLiteral is null)
            {
                continue;
            }

            var importedProducts = ParseProducts(arrayLiteral, source);

            foreach (var importedProduct in importedProducts)
            {
                try
                {
                    var name = TrimToNull(importedProduct.Name) ?? TrimToNull(importedProduct.Title);

                    if (name is null)
                    {
                        result.Skipped++;
                        continue;
                    }

                    var sourceName = Truncate(source, 128);
                    var externalId = BuildExternalId(sourceName, importedProduct, name);

                    if (productsByExternalId.TryGetValue(externalId, out var product))
                    {
                        UpdateProduct(product, importedProduct, sourceName, externalId, name);
                        result.Updated++;
                    }
                    else
                    {
                        product = new Product
                        {
                            Id = Guid.NewGuid(),
                            ExternalId = externalId,
                            CreatedAt = DateTimeOffset.UtcNow
                        };

                        UpdateProduct(product, importedProduct, sourceName, externalId, name);
                        dbContext.Products.Add(product);
                        productsByExternalId.Add(externalId, product);
                        result.Imported++;
                    }
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(
                        exception,
                        "Failed to import product from source {Source}",
                        source);
                    result.Skipped++;
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return result;
    }

    private static void UpdateProduct(
        Product product,
        ImportedProductDto importedProduct,
        string source,
        string externalId,
        string name)
    {
        var description = TrimToNull(importedProduct.Description);
        var combinedText = $"{name} {description}".Trim();
        var url = TrimToNull(importedProduct.Url);
        var sku = TrimToNull(importedProduct.Sku)
            ?? TrimToNull(importedProduct.Article)
            ?? TrimToNull(importedProduct.Id);

        product.ExternalId = externalId;
        product.Name = Truncate(name, 512);
        product.Brand = TruncateNullable(TrimToNull(importedProduct.Brand) ?? InferBrand(name), 128);
        product.Category = TruncateNullable(TrimToNull(importedProduct.Category), 128);
        product.Description = description;
        product.ImageUrl = TrimToNull(importedProduct.ImageUrl) ?? TrimToNull(importedProduct.Image);
        product.Sku = TruncateNullable(sku, 128);
        product.OzonUrl = TrimToNull(importedProduct.OzonUrl) ?? (source == "ozon" ? url : null);
        product.WbUrl = TrimToNull(importedProduct.WbUrl) ?? (source == "wildberries" ? url : null);
        product.Source = source;
        product.Viscosity = TruncateNullable(ExtractViscosity(combinedText), 32);
        product.ApiSpec = TruncateNullable(ExtractApiSpec(combinedText), 64);
        product.AceaSpec = TruncateNullable(ExtractAceaSpec(combinedText), 64);
        product.IlsacSpec = TruncateNullable(ExtractIlsacSpec(combinedText), 64);
        product.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static string BuildExternalId(
        string source,
        ImportedProductDto importedProduct,
        string name)
    {
        var sku = TrimToNull(importedProduct.Sku)
            ?? TrimToNull(importedProduct.Article)
            ?? TrimToNull(importedProduct.Id);

        if (sku is not null)
        {
            return Truncate($"{source}:{sku}", 256);
        }

        var url = TrimToNull(importedProduct.OzonUrl)
            ?? TrimToNull(importedProduct.WbUrl)
            ?? TrimToNull(importedProduct.Url);

        if (url is not null)
        {
            return Truncate($"{source}:{url}", 256);
        }

        return Truncate($"{source}:{NormalizeForExternalId(name)}", 256);
    }

    private static List<ImportedProductDto> ParseProducts(string arrayLiteral, string source)
    {
        var products = TryParseProductsFromJson(arrayLiteral, source);

        if (products.Count > 0)
        {
            return products;
        }

        var jsonCandidate = ConvertJavaScriptArrayToJson(arrayLiteral);
        products = TryParseProductsFromJson(jsonCandidate, source);

        return products.Count > 0
            ? products
            : ParseProductsWithRegexFallback(arrayLiteral, source);
    }

    private static List<ImportedProductDto> TryParseProductsFromJson(
        string arrayLiteral,
        string source)
    {
        var products = new List<ImportedProductDto>();

        try
        {
            using var document = JsonDocument.Parse(arrayLiteral, JsonDocumentOptions);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return products;
            }

            foreach (var element in document.RootElement.EnumerateArray())
            {
                var importedProduct = element.ValueKind switch
                {
                    JsonValueKind.Object => ReadObjectProduct(element),
                    JsonValueKind.Array => ReadArrayProduct(element, source),
                    _ => null
                };

                if (importedProduct is not null)
                {
                    products.Add(importedProduct);
                }
            }
        }
        catch (JsonException)
        {
            products.Clear();
        }

        return products;
    }

    private static ImportedProductDto ReadObjectProduct(JsonElement element)
    {
        return new ImportedProductDto
        {
            Id = GetStringProperty(element, "id")
                ?? GetStringProperty(element, "wbId")
                ?? GetStringProperty(element, "ozonId"),
            Name = GetStringProperty(element, "name"),
            Title = GetStringProperty(element, "title"),
            Brand = GetStringProperty(element, "brand"),
            Category = GetStringProperty(element, "category"),
            Description = GetStringProperty(element, "description"),
            Image = GetStringProperty(element, "image"),
            ImageUrl = GetStringProperty(element, "imageUrl"),
            Sku = GetStringProperty(element, "sku"),
            Article = GetStringProperty(element, "article"),
            OzonUrl = GetStringProperty(element, "ozonUrl"),
            WbUrl = GetStringProperty(element, "wbUrl"),
            Url = GetStringProperty(element, "url")
        };
    }

    private static ImportedProductDto? ReadArrayProduct(JsonElement element, string source)
    {
        var values = element.EnumerateArray()
            .Select(GetStringValue)
            .ToArray();

        if (values.Length == 0)
        {
            return null;
        }

        return new ImportedProductDto
        {
            Name = values.ElementAtOrDefault(0),
            Category = values.ElementAtOrDefault(1),
            Description = values.ElementAtOrDefault(2),
            Image = values.ElementAtOrDefault(3),
            Brand = source == "site-products" ? InferBrand(values.ElementAtOrDefault(0)) : null
        };
    }

    private static List<ImportedProductDto> ParseProductsWithRegexFallback(
        string arrayLiteral,
        string source)
    {
        var products = new List<ImportedProductDto>();

        foreach (var objectLiteral in ExtractObjectLiterals(arrayLiteral))
        {
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var matches = Regex.Matches(
                objectLiteral,
                @"[""']?(?<key>[A-Za-z_][A-Za-z0-9_]*)[""']?\s*:\s*(?:""(?<dq>(?:\\.|[^""\\])*)""|'(?<sq>(?:\\.|[^'\\])*)'|(?<bare>[^,}\r\n]+))",
                RegexOptions.Compiled);

            foreach (Match match in matches)
            {
                var value = match.Groups["dq"].Success
                    ? match.Groups["dq"].Value
                    : match.Groups["sq"].Success
                        ? match.Groups["sq"].Value
                        : match.Groups["bare"].Value.Trim();

                values[match.Groups["key"].Value] = value;
            }

            if (values.Count == 0)
            {
                continue;
            }

            products.Add(new ImportedProductDto
            {
                Id = GetValue(values, "id") ?? GetValue(values, "wbId") ?? GetValue(values, "ozonId"),
                Name = GetValue(values, "name"),
                Title = GetValue(values, "title"),
                Brand = GetValue(values, "brand"),
                Category = GetValue(values, "category"),
                Description = GetValue(values, "description"),
                Image = GetValue(values, "image"),
                ImageUrl = GetValue(values, "imageUrl"),
                Sku = GetValue(values, "sku"),
                Article = GetValue(values, "article"),
                OzonUrl = GetValue(values, "ozonUrl"),
                WbUrl = GetValue(values, "wbUrl"),
                Url = GetValue(values, "url")
            });
        }

        if (products.Count > 0)
        {
            return products;
        }

        return source == "site-products"
            ? ParseArrayProductsWithRegexFallback(arrayLiteral)
            : products;
    }

    private static List<ImportedProductDto> ParseArrayProductsWithRegexFallback(string arrayLiteral)
    {
        var products = new List<ImportedProductDto>();
        var matches = Regex.Matches(
            arrayLiteral,
            @"\[\s*""(?<name>(?:\\.|[^""\\])*)""\s*,\s*""(?<category>(?:\\.|[^""\\])*)""\s*,\s*""(?<description>(?:\\.|[^""\\])*)""\s*,\s*""(?<image>(?:\\.|[^""\\])*)""",
            RegexOptions.Compiled);

        foreach (Match match in matches)
        {
            var name = match.Groups["name"].Value;

            products.Add(new ImportedProductDto
            {
                Name = name,
                Category = match.Groups["category"].Value,
                Description = match.Groups["description"].Value,
                Image = match.Groups["image"].Value,
                Brand = InferBrand(name)
            });
        }

        return products;
    }

    private static string? ExtractAssignedArray(string script, string variableName)
    {
        var match = Regex.Match(
            script,
            $@"\b(?:const|let|var)\s+{Regex.Escape(variableName)}\s*=\s*\[",
            RegexOptions.CultureInvariant);

        if (!match.Success)
        {
            return null;
        }

        var arrayStart = script.IndexOf('[', match.Index);

        if (arrayStart < 0)
        {
            return null;
        }

        var arrayEnd = FindMatchingBracket(script, arrayStart, '[', ']');

        return arrayEnd < 0 ? null : script[arrayStart..(arrayEnd + 1)];
    }

    private static int FindMatchingBracket(
        string text,
        int startIndex,
        char open,
        char close)
    {
        var depth = 0;
        var quote = '\0';
        var isEscaped = false;

        for (var index = startIndex; index < text.Length; index++)
        {
            var current = text[index];

            if (quote != '\0')
            {
                if (isEscaped)
                {
                    isEscaped = false;
                    continue;
                }

                if (current == '\\')
                {
                    isEscaped = true;
                    continue;
                }

                if (current == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (current is '"' or '\'' or '`')
            {
                quote = current;
                continue;
            }

            if (current == open)
            {
                depth++;
                continue;
            }

            if (current != close)
            {
                continue;
            }

            depth--;

            if (depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    private static IEnumerable<string> ExtractObjectLiterals(string arrayLiteral)
    {
        for (var index = 0; index < arrayLiteral.Length; index++)
        {
            if (arrayLiteral[index] != '{')
            {
                continue;
            }

            var end = FindMatchingBracket(arrayLiteral, index, '{', '}');

            if (end < 0)
            {
                yield break;
            }

            yield return arrayLiteral[index..(end + 1)];
            index = end;
        }
    }

    private static string ConvertJavaScriptArrayToJson(string arrayLiteral)
    {
        var json = Regex.Replace(
            arrayLiteral,
            @"([{\[,]\s*)([A-Za-z_][A-Za-z0-9_]*)\s*:",
            "$1\"$2\":",
            RegexOptions.CultureInvariant);

        return Regex.Replace(
            json,
            @",\s*(?=[}\]])",
            string.Empty,
            RegexOptions.CultureInvariant);
    }

    private static string? ExtractViscosity(string value)
    {
        var match = Regex.Match(
            value,
            @"(?<![A-Z0-9])(?:0W[-\s]?20|0W[-\s]?30|5W[-\s]?20|5W[-\s]?30|5W[-\s]?40|10W[-\s]?30|10W[-\s]?40|15W[-\s]?40|20W[-\s]?50|75W[-\s]?90|80W[-\s]?90|85W[-\s]?90)(?![A-Z0-9])",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return null;
        }

        return Regex.Replace(
                match.Value.ToUpperInvariant(),
                @"W[-\s]?",
                "W-",
                RegexOptions.CultureInvariant)
            .Trim();
    }

    private static string? ExtractApiSpec(string value)
    {
        return ExtractSpec(value, @"\bAPI\s*(SP|SN|SM|SL|CI-4|CK-4|GL-4|GL-5)\b", "API");
    }

    private static string? ExtractAceaSpec(string value)
    {
        return ExtractSpec(value, @"\bACEA\s*(A3/B4|C2|C3|C4|C5|E7|E9)\b", "ACEA");
    }

    private static string? ExtractIlsacSpec(string value)
    {
        return ExtractSpec(value, @"\bILSAC\s*(GF-5|GF-6)\b", "ILSAC");
    }

    private static string? ExtractSpec(string value, string pattern, string prefix)
    {
        var match = Regex.Match(value, pattern, RegexOptions.IgnoreCase);
        return match.Success ? $"{prefix} {match.Groups[1].Value.ToUpperInvariant()}" : null;
    }

    private static string? GetStringProperty(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var property)
            ? GetStringValue(property)
            : null;
    }

    private static string? GetStringValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static string? GetValue(
        IReadOnlyDictionary<string, string?> values,
        string key)
    {
        return values.TryGetValue(key, out var value) ? value : null;
    }

    private static string? InferBrand(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var normalizedName = name.ToUpperInvariant();

        if (normalizedName.Contains("REPSOL", StringComparison.Ordinal)
            || normalizedName.StartsWith("RP ", StringComparison.Ordinal)
            || normalizedName.StartsWith("ELITE ", StringComparison.Ordinal))
        {
            return "Repsol";
        }

        if (normalizedName.Contains("LOPAL", StringComparison.Ordinal))
        {
            return "Lopal";
        }

        if (normalizedName.Contains("EURONOL", StringComparison.Ordinal))
        {
            return "Euronol";
        }

        if (normalizedName.Contains("SPECTROL", StringComparison.Ordinal))
        {
            return "Spectrol Premium";
        }

        if (normalizedName.Contains("SPECLUB", StringComparison.Ordinal))
        {
            return "SpecLub";
        }

        if (normalizedName.Contains("NANO GREASE", StringComparison.Ordinal))
        {
            return "Nano Grease";
        }

        if (normalizedName.Contains("LUXE", StringComparison.Ordinal))
        {
            return "Luxe";
        }

        if (normalizedName.Contains("NAVIGATOR", StringComparison.Ordinal))
        {
            return "Navigator";
        }

        if (normalizedName.Contains("PILOTS", StringComparison.Ordinal))
        {
            return "Pilots";
        }

        return null;
    }

    private static string NormalizeForExternalId(string value)
    {
        return Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", "-");
    }

    private static string? TrimToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string? TruncateNullable(string? value, int maxLength)
    {
        return value is null ? null : Truncate(value, maxLength);
    }

    private sealed class ImportedProductDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? Title { get; set; }

        public string? Brand { get; set; }

        public string? Category { get; set; }

        public string? Description { get; set; }

        public string? Image { get; set; }

        public string? ImageUrl { get; set; }

        public string? Sku { get; set; }

        public string? Article { get; set; }

        public string? OzonUrl { get; set; }

        public string? WbUrl { get; set; }

        public string? Url { get; set; }
    }
}
