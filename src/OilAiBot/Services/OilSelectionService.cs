using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class OilSelectionService(OilBotDbContext dbContext) : IOilSelectionService
{
    private const string NoProductsNote =
        "В каталоге не нашёл подходящих моторных масел по предварительным параметрам. Нужно уточнить допуск производителя или проверить каталог вручную.";

    private const string PreliminaryNote =
        "Подбор предварительный по общим параметрам автомобиля и каталога, без точного допуска производителя.";

    private static readonly string[] ExcludedTerms =
    [
        "антифриз",
        "antifreeze",
        "трансмиссион",
        "transmission",
        "гидравличес",
        "hidro",
        "hydraulic",
        "редуктор",
        "reduct",
        "компрессор",
        "compress",
        "трактор",
        "traktor",
        "смазка",
        "grease",
        "atf",
        "75w-90",
        "80w-90",
        "85w-90"
    ];

    public async Task<OilSelectionResult> SelectEngineOilAsync(
        VehicleDraft draft,
        CancellationToken cancellationToken)
    {
        var products = await dbContext.Products
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var motorOils = products
            .Where(IsMotorOilCandidate)
            .DistinctBy(GetProductDistinctKey)
            .ToList();

        var selected = IsHyundaiSantaFe2021Engine20(draft)
            ? SelectForHyundaiSantaFe2021Engine20(motorOils)
            : SelectFallback(motorOils);

        if (selected.Count == 0)
        {
            return new OilSelectionResult
            {
                Products = [],
                RecommendationNote = NoProductsNote
            };
        }

        return new OilSelectionResult
        {
            Products = selected
                .Select(ToCandidate)
                .ToList(),
            RecommendationNote = PreliminaryNote
        };
    }

    private static List<Product> SelectForHyundaiSantaFe2021Engine20(List<Product> motorOils)
    {
        var primary = motorOils
            .Where(product => IsViscosity(product, "5W-30"))
            .OrderBy(GetProductRank)
            .ToList();

        if (primary.Count >= 3)
        {
            return primary.Take(5).ToList();
        }

        return primary
            .Concat(motorOils.Where(product => IsViscosity(product, "5W-40")))
            .DistinctBy(GetProductDistinctKey)
            .OrderBy(GetProductRank)
            .Take(5)
            .ToList();
    }

    private static List<Product> SelectFallback(List<Product> motorOils)
    {
        return motorOils
            .Where(product => IsViscosity(product, "5W-30") || IsViscosity(product, "5W-40"))
            .OrderBy(GetProductRank)
            .Take(5)
            .ToList();
    }

    private static OilProductCandidate ToCandidate(Product product)
    {
        return new OilProductCandidate
        {
            Name = product.Name,
            Brand = product.Brand,
            Viscosity = product.Viscosity,
            ApiSpec = product.ApiSpec,
            AceaSpec = product.AceaSpec,
            IlsacSpec = product.IlsacSpec,
            Description = product.Description,
            OzonUrl = product.OzonUrl,
            WbUrl = product.WbUrl
        };
    }

    private static int GetProductRank(Product product)
    {
        return GetViscosityRank(product)
            + GetApiSpecRank(product)
            + GetIlsacSpecRank(product);
    }

    private static int GetViscosityRank(Product product)
    {
        if (IsViscosity(product, "5W-30"))
        {
            return 0;
        }

        return IsViscosity(product, "5W-40") ? 100 : 200;
    }

    private static int GetApiSpecRank(Product product)
    {
        if (HasSpec(product.ApiSpec, "API SP"))
        {
            return 0;
        }

        return HasSpec(product.ApiSpec, "API SN") ? 10 : 20;
    }

    private static int GetIlsacSpecRank(Product product)
    {
        if (HasSpec(product.IlsacSpec, "ILSAC GF-6"))
        {
            return 0;
        }

        return HasSpec(product.IlsacSpec, "ILSAC GF-5") ? 3 : 6;
    }

    private static bool IsMotorOilCandidate(Product product)
    {
        var text = $"{product.Category} {product.Name} {product.Description}".ToLowerInvariant();

        if (ExcludedTerms.Any(term => text.Contains(term, StringComparison.Ordinal)))
        {
            return false;
        }

        return IsViscosity(product, "5W-30")
            || IsViscosity(product, "5W-40");
    }

    private static bool IsViscosity(Product product, string viscosity)
    {
        return string.Equals(product.Viscosity, viscosity, StringComparison.OrdinalIgnoreCase)
            || product.Name.Contains(viscosity, StringComparison.OrdinalIgnoreCase)
            || product.Name.Contains(viscosity.Replace("-", string.Empty), StringComparison.OrdinalIgnoreCase)
            || (product.Description?.Contains(viscosity, StringComparison.OrdinalIgnoreCase) ?? false)
            || (product.Description?.Contains(viscosity.Replace("-", string.Empty), StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static bool HasSpec(string? value, string spec)
    {
        return value?.Contains(spec, StringComparison.OrdinalIgnoreCase) ?? false;
    }

    private static string GetProductDistinctKey(Product product)
    {
        return string.Join(
            "|",
            NormalizeKeyPart(product.Name),
            NormalizeKeyPart(product.Viscosity),
            NormalizeKeyPart(product.ApiSpec),
            NormalizeKeyPart(product.AceaSpec),
            NormalizeKeyPart(product.IlsacSpec));
    }

    private static string NormalizeKeyPart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return Regex.Replace(value.Trim().ToLowerInvariant(), @"\s+", " ");
    }

    private static bool IsHyundaiSantaFe2021Engine20(VehicleDraft draft)
    {
        var brand = draft.Brand ?? string.Empty;
        var model = draft.Model ?? string.Empty;
        var engine = draft.Engine ?? string.Empty;
        var isHyundai = brand.Contains("hyundai", StringComparison.OrdinalIgnoreCase)
            || brand.Contains("хендай", StringComparison.OrdinalIgnoreCase);
        var isSantaFe = model.Contains("santa", StringComparison.OrdinalIgnoreCase)
            || model.Contains("санта", StringComparison.OrdinalIgnoreCase)
            || model.Contains("fe", StringComparison.OrdinalIgnoreCase)
            || model.Contains("фе", StringComparison.OrdinalIgnoreCase);
        var isEngine20 = engine.Contains("2.0", StringComparison.OrdinalIgnoreCase)
            || engine.Equals("2", StringComparison.OrdinalIgnoreCase);

        return draft.Year == 2021 && isHyundai && isSantaFe && isEngine20;
    }
}
