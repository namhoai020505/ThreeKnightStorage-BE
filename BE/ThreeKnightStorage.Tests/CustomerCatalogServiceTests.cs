using Microsoft.EntityFrameworkCore;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class CustomerCatalogServiceTests
{
    private static ThreeKnightStorageDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"CatalogTests_{Guid.NewGuid()}")
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    [Fact]
    public async Task GetAvailableUnitsAndFacilityCatalog_ExcludesUnitsWithoutPublishedFacilityRate()
    {
        await using var db = CreateInMemoryDbContext();
        var vnTz = ThreeKnightStorage.Infrastructure.Common.TimeZoneHelper.ResolveTimeZone(TimezoneConstants.DefaultVietnam);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, vnTz).DateTime);

        db.Facilities.Add(new Facility
        {
            Id = 1,
            Code = "FAC-01",
            Name = "Facility 1",
            AddressLine = "123 Street",
            City = "HCM",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = FacilityStatusConstants.Active
        });

        db.UnitTypes.AddRange(
            new UnitType { Id = 1, Code = "S-DRY", Name = "Small Dry", WidthM = 1, LengthM = 2, HeightM = 2.5m, AreaM2 = 2, VolumeM3 = 5, IsActive = true },
            new UnitType { Id = 5, Code = "XL-CLIMATE", Name = "XL Climate", WidthM = 4, LengthM = 4, HeightM = 2.5m, AreaM2 = 16, VolumeM3 = 40, IsActive = true }
        );

        // Unit type 1 has a published FacilityRate; unit type 5 does NOT (even though unit B-109 has CustomMonthlyRate > 0).
        db.FacilityRates.Add(new FacilityRate
        {
            Id = 1,
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1000m,
            DepositAmount = 1000m,
            BookingFee = 50m,
            ValidFrom = today.AddDays(-1)
        });

        db.StorageUnits.AddRange(
            new StorageUnit
            {
                Id = 10,
                FacilityId = 1,
                UnitTypeId = 1,
                UnitCode = "A-101",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CustomMonthlyRate = 1000m
            },
            new StorageUnit
            {
                Id = 11,
                FacilityId = 1,
                UnitTypeId = 5,
                UnitCode = "B-109",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CustomMonthlyRate = 2000m
            },
            new StorageUnit
            {
                Id = 12,
                FacilityId = 1,
                UnitTypeId = 5,
                UnitCode = "B-110",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CustomMonthlyRate = null
            }
        );
        await db.SaveChangesAsync();

        var service = new CustomerCatalogService(db);

        var v1Units = await service.GetAvailableUnitsAsync(facilityId: 1, unitTypeId: null, areaId: null, startDate: today, durationMonths: 1);
        var facilities = await service.GetFacilitiesAsync();
        var facilityDetail = await service.GetFacilityAsync(1);

        Assert.Single(v1Units);
        Assert.Equal("A-101", v1Units[0].UnitCode);

        Assert.Single(facilities);
        Assert.Equal(1, facilities[0].AvailableUnitCount);

        Assert.NotNull(facilityDetail);
        Assert.Equal(2, facilityDetail!.UnitTypes.Count);
        Assert.Null(facilityDetail.UnitTypes.Single(ut => ut.UnitTypeId == 5).MonthlyRate);
    }

    [Fact]
    public async Task GetAvailablePromotions_And_CaseInsensitiveQuote_WorkAccurately()
    {
        await using var db = CreateInMemoryDbContext();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        db.Facilities.AddRange(
            new Facility { Id = 1, Code = "HCM-TD", Name = "Kho Thủ Đức", AddressLine = "1 Võ Văn Ngân", City = "HCMC", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active },
            new Facility { Id = 2, Code = "HN-CG", Name = "Kho Cầu Giấy", AddressLine = "1 Cầu Giấy", City = "Hanoi", Timezone = "Asia/Ho_Chi_Minh", Status = FacilityStatusConstants.Active }
        );
        db.UnitTypes.Add(new UnitType { Id = 1, Code = "S-DRY", Name = "Kho tiêu chuẩn 3m2", WidthM = 1.5m, LengthM = 2m, HeightM = 2.5m, AreaM2 = 3m, VolumeM3 = 7.5m, IsActive = true });
        db.FacilityRates.Add(new FacilityRate { Id = 1, FacilityId = 1, UnitTypeId = 1, MonthlyRate = 1_000_000m, DepositAmount = 1_000_000m, BookingFee = 0m, ValidFrom = today.AddDays(-5) });

        db.Promotions.AddRange(
            new Promotion
            {
                Id = 1,
                Code = "WELCOME10",
                Name = "Ưu đãi chào mừng 10%",
                Description = "Giảm 10% tối đa 200k",
                DiscountType = PromotionDiscountTypeConstants.Percentage,
                DiscountValue = 10m,
                MaxDiscountAmount = 200_000m,
                UsageLimit = 10,
                PerCustomerLimit = 1,
                ValidFrom = now.AddDays(-1),
                ValidTo = now.AddDays(30),
                IsActive = true
            },
            new Promotion
            {
                Id = 2,
                Code = "LONGTERM3M",
                Name = "Ưu đãi thuê dài hạn 3 tháng",
                DiscountType = PromotionDiscountTypeConstants.Fixed,
                DiscountValue = 150_000m,
                ValidFrom = now.AddDays(-1),
                ValidTo = now.AddDays(30),
                IsActive = true,
                PromotionRules =
                {
                    new PromotionRule { RuleType = "minimum_months", Operator = "gte", RuleValue = "3" },
                    new PromotionRule { RuleType = "facility", Operator = "eq", RuleValue = "1" }
                }
            },
            new Promotion
            {
                Id = 3,
                Code = "DOWNGRADE-SECRET99",
                Name = "Voucher hạ cấp riêng tư",
                DiscountType = PromotionDiscountTypeConstants.Percentage,
                DiscountValue = 10m,
                ValidFrom = now.AddDays(-1),
                ValidTo = now.AddDays(30),
                IsActive = true
            }
        );
        await db.SaveChangesAsync();

        var catalog = new CustomerCatalogService(db);
        var listFor1Mo = await catalog.GetAvailablePromotionsAsync(customerId: 99, facilityId: 1, unitTypeId: 1, durationMonths: 1);

        // Private DOWNGRADE voucher of another customer is hidden
        Assert.Equal(2, listFor1Mo.Count);
        Assert.DoesNotContain(listFor1Mo, p => p.Code == "DOWNGRADE-SECRET99");

        var welcome = Assert.Single(listFor1Mo, p => p.Code == "WELCOME10");
        Assert.True(welcome.IsEligible);
        Assert.Equal(10, welcome.RemainingUses);

        var longTerm1Mo = Assert.Single(listFor1Mo, p => p.Code == "LONGTERM3M");
        Assert.False(longTerm1Mo.IsEligible);
        Assert.Contains("3 tháng", longTerm1Mo.IneligibleReason);

        var listFor3Mo = await catalog.GetAvailablePromotionsAsync(customerId: 99, facilityId: 1, unitTypeId: 1, durationMonths: 3);
        Assert.True(listFor3Mo.Single(p => p.Code == "LONGTERM3M").IsEligible);

        // PricingEngine matches lowercase code case-insensitively
        var engine = new PricingEngine(db);
        var quote = await engine.CalculateQuoteAsync(new ThreeKnightStorage.Contracts.Customer.Facilities.PricingQuoteRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            StartDate = today,
            DurationMonths = 1,
            PromotionCode = "  welcome10 "
        }, customerId: 99);

        Assert.Equal("WELCOME10", quote.AppliedPromotionCode);
        Assert.Equal(100_000m, quote.DiscountAmount);
    }
}
