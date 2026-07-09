namespace OilAiBot.Models;

public sealed class VinDecodeResult
{
    public bool IsSuccess { get; set; }

    public string? ErrorMessage { get; set; }

    public string? VinMasked { get; set; }

    public VinVehicleInfo? VehicleInfo { get; set; }

    public string? Brand => VehicleInfo?.Brand;

    public string? Model => VehicleInfo?.Model;

    public int? Year => VehicleInfo?.Year;

    public string? Engine => VehicleInfo?.Engine;

    public string? FuelType => VehicleInfo?.FuelType;

    public string? VehicleType => VehicleInfo?.VehicleType;

    public string? BodyClass => VehicleInfo?.BodyClass;

    public string? RawProviderName => VehicleInfo?.RawProviderName;
}
