using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed class OilSelectionService(
    OilBotDbContext dbContext,
    ILogger<OilSelectionService> logger) : IOilSelectionService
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

        var profile = BuildVehicleProfile(draft);
        var selected = SelectByVehicleProfile(motorOils, profile)
            .Take(5)
            .ToList();

        logger.LogInformation(
            "Oil selection loaded {ProductsCount} products, {MotorOilCandidatesCount} motor oil candidates. Profile: Brand={Brand}, Model={Model}, Year={Year}, Engine={Engine}, FuelType={FuelType}, EngineVolume={EngineVolume}",
            products.Count,
            motorOils.Count,
            profile.Brand,
            profile.Model,
            profile.Year,
            profile.Engine,
            profile.FuelType,
            profile.EngineVolume);

        foreach (var rankedProduct in selected)
        {
            logger.LogInformation(
                "Selected oil candidate Rank={Rank}: {Name}, Viscosity={Viscosity}, API={ApiSpec}, ACEA={AceaSpec}, ILSAC={IlsacSpec}",
                rankedProduct.Rank,
                rankedProduct.Product.Name,
                rankedProduct.Product.Viscosity,
                rankedProduct.Product.ApiSpec,
                rankedProduct.Product.AceaSpec,
                rankedProduct.Product.IlsacSpec);
        }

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
                .Select(rankedProduct => ToCandidate(rankedProduct.Product))
                .ToList(),
            RecommendationNote = PreliminaryNote
        };
    }

    private static List<RankedProduct> SelectByVehicleProfile(
        List<Product> motorOils,
        VehicleOilProfile profile)
    {
        return motorOils
            .Where(product => IsViscosity(product, "5W-30") || IsViscosity(product, "5W-40"))
            .Select(product => new RankedProduct(product, GetProductRank(product, profile)))
            .OrderBy(rankedProduct => rankedProduct.Rank)
            .ThenBy(rankedProduct => rankedProduct.Product.Name)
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

    private static int GetProductRank(Product product, VehicleOilProfile profile)
    {
        return profile.IsDiesel
            ? GetDieselRank(product)
            : GetGasolineOrUnknownRank(product);
    }

    private static int GetDieselRank(Product product)
    {
        return GetBrandRank(product)
            + GetDieselViscosityRank(product)
            + GetDieselAceaSpecRank(product)
            + GetDieselTextRank(product)
            + GetDieselIlsacSpecRank(product)
            + GetLinkRank(product);
    }

    private static int GetGasolineOrUnknownRank(Product product)
    {
        return GetBrandRank(product)
            + GetGasolineOrUnknownViscosityRank(product)
            + GetGasolineOrUnknownAceaSpecRank(product)
            + GetApiSpecRank(product)
            + GetGasolineOrUnknownIlsacSpecRank(product)
            + GetLinkRank(product);
    }

    private static int GetBrandRank(Product product)
    {
        var brand = product.Brand ?? string.Empty;
        var name = product.Name;
        var text = $"{brand} {name}";

        if (text.Contains("Repsol", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(text, @"(?<![A-ZА-Я0-9])RP(?![A-ZА-Я0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || name.Contains("Leader", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Elite", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        return text.Contains("Lopal", StringComparison.OrdinalIgnoreCase) ? 50 : 150;
    }

    private static int GetDieselViscosityRank(Product product)
    {
        if (IsViscosity(product, "5W-30"))
        {
            return 0;
        }

        return IsViscosity(product, "5W-40") ? 80 : 300;
    }

    private static int GetGasolineOrUnknownViscosityRank(Product product)
    {
        if (IsViscosity(product, "5W-30"))
        {
            return 0;
        }

        return IsViscosity(product, "5W-40") ? 100 : 300;
    }

    private static int GetDieselAceaSpecRank(Product product)
    {
        if (HasAceaSpec(product, "C3"))
        {
            return 0;
        }

        if (HasAceaSpec(product, "C2"))
        {
            return 35;
        }

        return string.IsNullOrWhiteSpace(product.AceaSpec) ? 280 : 220;
    }

    private static int GetGasolineOrUnknownAceaSpecRank(Product product)
    {
        return HasAnyAceaSpec(product) ? 0 : 8;
    }

    private static int GetDieselTextRank(Product product)
    {
        if (HasAceaC2OrC3(product))
        {
            return 0;
        }

        return HasDieselText(product) ? -50 : 0;
    }

    private static int GetApiSpecRank(Product product)
    {
        if (HasSpec(product.ApiSpec, "API SP"))
        {
            return 0;
        }

        return HasSpec(product.ApiSpec, "API SN") ? 10 : 20;
    }

    private static int GetDieselIlsacSpecRank(Product product)
    {
        if (HasAceaC2OrC3(product))
        {
            return 0;
        }

        return string.IsNullOrWhiteSpace(product.IlsacSpec) ? 0 : 160;
    }

    private static int GetGasolineOrUnknownIlsacSpecRank(Product product)
    {
        if (HasSpec(product.IlsacSpec, "ILSAC GF-6"))
        {
            return 0;
        }

        return HasSpec(product.IlsacSpec, "ILSAC GF-5") ? 3 : 6;
    }

    private static int GetLinkRank(Product product)
    {
        return string.IsNullOrWhiteSpace(product.OzonUrl) && string.IsNullOrWhiteSpace(product.WbUrl)
            ? 5
            : 0;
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

    private static bool HasAceaSpec(Product product, string spec)
    {
        if (string.IsNullOrWhiteSpace(product.AceaSpec))
        {
            return false;
        }

        return Regex.IsMatch(
            product.AceaSpec,
            $@"(?<![A-ZА-Я0-9])ACEA\s*{Regex.Escape(spec)}(?![A-ZА-Я0-9])|(?<![A-ZА-Я0-9]){Regex.Escape(spec)}(?![A-ZА-Я0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool HasAceaC2OrC3(Product product)
    {
        return HasAceaSpec(product, "C3")
            || HasAceaSpec(product, "C2");
    }

    private static bool HasAnyAceaSpec(Product product)
    {
        return !string.IsNullOrWhiteSpace(product.AceaSpec);
    }

    private static bool HasDieselText(Product product)
    {
        var text = BuildProductSearchText(product);

        return text.Contains("diesel", StringComparison.Ordinal)
            || text.Contains("дизель", StringComparison.Ordinal)
            || text.Contains("дизел", StringComparison.Ordinal)
            || text.Contains("dpf", StringComparison.Ordinal)
            || text.Contains("сажев", StringComparison.Ordinal);
    }

    private static string BuildProductSearchText(Product product)
    {
        return string.Join(
                " ",
                product.Name,
                product.Brand,
                product.Category,
                product.Description,
                product.Viscosity,
                product.ApiSpec,
                product.AceaSpec,
                product.IlsacSpec)
            .ToLowerInvariant()
            .Replace('ё', 'е');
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

    private static VehicleOilProfile BuildVehicleProfile(VehicleDraft draft)
    {
        // Brand/model/year are kept for logging and future OEM approval tables only.
        // Until that table exists, ranking must stay generic and based on product specs.
        var engine = NormalizeVehicleText(draft.Engine);
        var isDiesel = ContainsAny(engine, "диз", "дизель", "diesel");
        var isGasoline = ContainsAny(engine, "бенз", "бензин", "gasoline");
        var fuel = isDiesel
            ? VehicleFuelType.Diesel
            : isGasoline ? VehicleFuelType.Gasoline : VehicleFuelType.Unknown;

        return new VehicleOilProfile(
            Brand: draft.Brand,
            Model: draft.Model,
            Year: draft.Year,
            Engine: draft.Engine,
            FuelType: fuel,
            EngineVolume: ExtractEngineVolume(engine));
    }

    private static decimal? ExtractEngineVolume(string engine)
    {
        var match = Regex.Match(
            engine,
            @"(?<!\d)(?<value>\d{1,2}(?:[\.,]\d)?)(?!\d)",
            RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return null;
        }

        var value = match.Groups["value"].Value.Replace(',', '.');

        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var engineLiters)
            ? engineLiters
            : null;
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        return terms.Any(term => text.Contains(term, StringComparison.Ordinal));
    }

    private static string NormalizeVehicleText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return Regex.Replace(value.Trim().ToLowerInvariant().Replace('ё', 'е'), @"\s+", " ");
    }

    private sealed record RankedProduct(Product Product, int Rank);

    private sealed record VehicleOilProfile(
        string? Brand,
        string? Model,
        int? Year,
        string? Engine,
        VehicleFuelType FuelType,
        decimal? EngineVolume)
    {
        public bool IsDiesel => FuelType == VehicleFuelType.Diesel;
    }

    private enum VehicleFuelType
    {
        Unknown,
        Diesel,
        Gasoline
    }
}
