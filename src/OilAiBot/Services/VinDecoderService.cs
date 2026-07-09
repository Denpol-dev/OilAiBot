using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using OilAiBot.Models;

namespace OilAiBot.Services;

public sealed partial class VinDecoderService(HttpClient httpClient, ILogger<VinDecoderService> logger) : IVinDecoderService
{
    private const string ProviderName = "NHTSA vPIC";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<VinDecodeResult> DecodeAsync(string vin, int? modelYear, CancellationToken cancellationToken)
    {
        var normalizedVin = NormalizeVin(vin);
        var vinMasked = MaskVin(normalizedVin);

        if (!TryValidateVin(normalizedVin, out var validationError))
        {
            logger.LogInformation(
                "VIN validation failed before provider call. VinMasked={VinMasked}, Error={Error}",
                vinMasked,
                validationError);

            return new VinDecodeResult
            {
                IsSuccess = false,
                ErrorMessage = validationError,
                VinMasked = vinMasked
            };
        }

        var requestPath = $"api/vehicles/DecodeVinValuesExtended/{Uri.EscapeDataString(normalizedVin)}?format=json";
        if (modelYear is > 0)
        {
            requestPath += $"&modelyear={modelYear.Value.ToString(CultureInfo.InvariantCulture)}";
        }

        try
        {
            logger.LogInformation(
                "Calling VIN decoder provider. Provider={Provider}, VinMasked={VinMasked}, ModelYear={ModelYear}",
                ProviderName,
                vinMasked,
                modelYear);

            using var response = await httpClient.GetAsync(requestPath, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogInformation(
                    "VIN decoder provider returned non-success status. Provider={Provider}, VinMasked={VinMasked}, StatusCode={StatusCode}",
                    ProviderName,
                    vinMasked,
                    (int)response.StatusCode);

                return new VinDecodeResult
                {
                    IsSuccess = false,
                    ErrorMessage = "VIN decoder service is temporarily unavailable.",
                    VinMasked = vinMasked
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var providerResponse = await JsonSerializer.DeserializeAsync<NhtsaVinDecodeResponse>(
                stream,
                JsonOptions,
                cancellationToken);

            var providerResult = providerResponse?.Results?.FirstOrDefault();
            if (providerResult is null)
            {
                logger.LogInformation(
                    "VIN decoder provider returned no results. Provider={Provider}, VinMasked={VinMasked}",
                    ProviderName,
                    vinMasked);

                return new VinDecodeResult
                {
                    IsSuccess = false,
                    ErrorMessage = "VIN decoder did not return vehicle data.",
                    VinMasked = vinMasked
                };
            }

            var vehicleInfo = BuildVehicleInfo(providerResult);
            if (!HasAnyVehicleData(vehicleInfo))
            {
                logger.LogInformation(
                    "VIN decoder provider returned empty vehicle data. Provider={Provider}, VinMasked={VinMasked}, ErrorCode={ErrorCode}",
                    ProviderName,
                    vinMasked,
                    TrimProviderValue(providerResult.ErrorCode));

                return new VinDecodeResult
                {
                    IsSuccess = false,
                    ErrorMessage = "VIN decoder could not confidently identify the vehicle.",
                    VinMasked = vinMasked
                };
            }

            logger.LogInformation(
                "VIN decoded. Provider={Provider}, VinMasked={VinMasked}, Make={Make}, Model={Model}, Year={Year}, FuelType={FuelType}, VehicleType={VehicleType}, BodyClass={BodyClass}",
                ProviderName,
                vinMasked,
                vehicleInfo.Brand,
                vehicleInfo.Model,
                vehicleInfo.Year,
                vehicleInfo.FuelType,
                vehicleInfo.VehicleType,
                vehicleInfo.BodyClass);

            return new VinDecodeResult
            {
                IsSuccess = true,
                VinMasked = vinMasked,
                VehicleInfo = vehicleInfo
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogInformation(
                ex,
                "VIN decoder provider call failed. Provider={Provider}, VinMasked={VinMasked}",
                ProviderName,
                vinMasked);

            return new VinDecodeResult
            {
                IsSuccess = false,
                ErrorMessage = "VIN decoder service is temporarily unavailable.",
                VinMasked = vinMasked
            };
        }
    }

    public static string NormalizeVin(string? vin)
    {
        return string.IsNullOrWhiteSpace(vin)
            ? string.Empty
            : VinCleanupRegex().Replace(vin, string.Empty).ToUpperInvariant();
    }

    public static string MaskVin(string? vin)
    {
        var normalizedVin = NormalizeVin(vin);
        return normalizedVin.Length == 17
            ? $"{normalizedVin[..3]}**********{normalizedVin[^4..]}"
            : "VIN********";
    }

    public static bool TryValidateVin(string normalizedVin, out string errorMessage)
    {
        if (normalizedVin.Length != 17)
        {
            errorMessage = "VIN must contain exactly 17 characters.";
            return false;
        }

        if (!VinAllowedCharactersRegex().IsMatch(normalizedVin))
        {
            errorMessage = "VIN may contain only Latin letters and digits.";
            return false;
        }

        if (normalizedVin.Contains('I') || normalizedVin.Contains('O') || normalizedVin.Contains('Q'))
        {
            errorMessage = "VIN must not contain I, O or Q.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static VinVehicleInfo BuildVehicleInfo(NhtsaVinResult result)
    {
        var fuelType = NormalizeFuelType(result.FuelTypePrimary);
        var displacement = NormalizeDisplacement(result.DisplacementL);
        var engineModel = TrimProviderValue(result.EngineModel);

        return new VinVehicleInfo
        {
            Brand = TrimProviderValue(result.Make),
            Model = TrimProviderValue(result.Model),
            Year = ParseYear(result.ModelYear),
            Engine = BuildEngineDescription(displacement, fuelType, engineModel),
            FuelType = fuelType,
            VehicleType = TrimProviderValue(result.VehicleType),
            BodyClass = TrimProviderValue(result.BodyClass),
            RawProviderName = ProviderName
        };
    }

    private static string? BuildEngineDescription(string? displacement, string? fuelType, string? engineModel)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(displacement))
        {
            parts.Add(displacement);
        }

        if (!string.IsNullOrWhiteSpace(fuelType))
        {
            parts.Add(fuelType);
        }

        if (!string.IsNullOrWhiteSpace(engineModel))
        {
            parts.Add(Shorten(engineModel, 36));
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private static bool HasAnyVehicleData(VinVehicleInfo vehicleInfo)
    {
        return !string.IsNullOrWhiteSpace(vehicleInfo.Brand)
            || !string.IsNullOrWhiteSpace(vehicleInfo.Model)
            || vehicleInfo.Year is not null
            || !string.IsNullOrWhiteSpace(vehicleInfo.Engine)
            || !string.IsNullOrWhiteSpace(vehicleInfo.FuelType)
            || !string.IsNullOrWhiteSpace(vehicleInfo.VehicleType)
            || !string.IsNullOrWhiteSpace(vehicleInfo.BodyClass);
    }

    private static string? NormalizeFuelType(string? fuelType)
    {
        var normalized = TrimProviderValue(fuelType);
        if (normalized is null)
        {
            return null;
        }

        if (normalized.Contains("diesel", StringComparison.OrdinalIgnoreCase))
        {
            return "дизель";
        }

        if (normalized.Contains("gasoline", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("petrol", StringComparison.OrdinalIgnoreCase))
        {
            return "бензин";
        }

        return normalized;
    }

    private static string? NormalizeDisplacement(string? displacement)
    {
        var normalized = TrimProviderValue(displacement);
        if (normalized is null)
        {
            return null;
        }

        normalized = normalized.Replace(',', '.');
        if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var liters) || liters <= 0)
        {
            return null;
        }

        return $"{liters:0.#}";
    }

    private static int? ParseYear(string? year)
    {
        var normalized = TrimProviderValue(year);
        return int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedYear)
            ? parsedYear
            : null;
    }

    private static string? TrimProviderValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Equals("not applicable", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("not available", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("n/a", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("0", StringComparison.OrdinalIgnoreCase)
                ? null
                : trimmed;
    }

    private static string Shorten(string value, int maxLength)
    {
        return value.Length <= maxLength
            ? value
            : value[..maxLength].TrimEnd();
    }

    [GeneratedRegex(@"[\s-]+", RegexOptions.Compiled)]
    private static partial Regex VinCleanupRegex();

    [GeneratedRegex(@"^[A-Z0-9]+$", RegexOptions.Compiled)]
    private static partial Regex VinAllowedCharactersRegex();

    private sealed class NhtsaVinDecodeResponse
    {
        public List<NhtsaVinResult>? Results { get; set; }
    }

    private sealed class NhtsaVinResult
    {
        public string? Make { get; set; }

        public string? Model { get; set; }

        public string? ModelYear { get; set; }

        public string? DisplacementL { get; set; }

        public string? EngineModel { get; set; }

        public string? FuelTypePrimary { get; set; }

        public string? VehicleType { get; set; }

        public string? BodyClass { get; set; }

        public string? ErrorCode { get; set; }
    }
}
