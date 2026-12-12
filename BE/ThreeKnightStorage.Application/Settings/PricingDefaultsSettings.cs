namespace ThreeKnightStorage.Application.Settings;

public sealed class PricingDefaultsSettings
{
    public const string SectionName = "PricingDefaultsSettings";

    public bool AutoSeedWhenEmpty { get; set; } = true;
    public decimal DefaultPricePerSquareMeter { get; set; } = 100m;

    public List<DefaultStorageCategoryOption> DefaultCategories { get; set; } =
    [
        new() { Name = "Kho hàng khô", SurchargeAmount = 0m, IsActive = true },
        new() { Name = "Kho mát điều hòa", SurchargeAmount = 500m, IsActive = true },
        new() { Name = "Kho lạnh / Thủy hải sản", SurchargeAmount = 1000m, IsActive = true },
        new() { Name = "Kho hóa chất", SurchargeAmount = 2000m, IsActive = true },
        new() { Name = "Kho sưởi ấm", SurchargeAmount = 800m, IsActive = true },
        new() { Name = "Kho tài liệu / Hồ sơ", SurchargeAmount = 300m, IsActive = true }
    ];
}

public sealed class DefaultStorageCategoryOption
{
    public string Name { get; set; } = string.Empty;
    public decimal SurchargeAmount { get; set; }
    public bool IsActive { get; set; } = true;
}
