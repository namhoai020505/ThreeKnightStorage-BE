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
}
