using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ThreeKnightStorage.Contracts.Customer.Rentals;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class CustomerStoredItemServiceTests
{
    private static ThreeKnightStorageDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    [Fact]
    public async Task DeclareUpdateDelete_AreDecommissioned_AndThrowFeatureDecommissioned()
    {
        await using var db = CreateInMemoryDbContext();
        db.RentalAgreements.Add(new RentalAgreement
        {
            Id = 100,
            AgreementNo = "AGR-001",
            CustomerId = 7,
            FacilityId = 1,
            ReservationId = 10,
            PolicyVersionId = 1,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new CustomerStoredItemService(db);

        var declareEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.DeclareStoredItemsAsync(
                customerId: 7,
                agreementId: 100,
                new DeclareStoredItemsRequest([new CreateStoredItemDto("Sofa", StoredItemCategoryConstants.Furniture, null, 1, 5_000_000m)])));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, declareEx.Error.Code);

        var updateEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.UpdateStoredItemAsync(
                customerId: 7,
                agreementId: 100,
                itemId: 1,
                new UpdateStoredItemRequest("Sofa", StoredItemCategoryConstants.Furniture, null, 1, 5_000_000m, ItemRiskClassificationConstants.Standard, null)));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, updateEx.Error.Code);

        var deleteEx = await Assert.ThrowsAsync<AppForbiddenException>(() =>
            service.DeleteStoredItemAsync(customerId: 7, agreementId: 100, itemId: 1));
        Assert.Equal(StoredItemErrors.FeatureDecommissioned.Code, deleteEx.Error.Code);
    }

    [Fact]
    public async Task GetDeclaredStoredItems_LegacyRows_RemainsReadableForAuditCompatibility()
    {
        await using var db = CreateInMemoryDbContext();
        db.RentalAgreements.Add(new RentalAgreement
        {
            Id = 100,
            AgreementNo = "AGR-001",
            CustomerId = 7,
            FacilityId = 1,
            ReservationId = 10,
            PolicyVersionId = 1,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        db.StoredItems.Add(new StoredItem
        {
            Id = 1,
            AgreementId = 100,
            ItemName = "Tài liệu kế toán",
            Category = StoredItemCategoryConstants.Documents,
            Quantity = 5,
            EstimatedValue = 1_000_000m,
            RiskClassification = ItemRiskClassificationConstants.Standard,
            DeclaredAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync();

        var service = new CustomerStoredItemService(db);
        var result = await service.GetDeclaredStoredItemsAsync(customerId: 7, agreementId: 100);

        Assert.NotNull(result);
        Assert.Equal(100, result.AgreementId);
        Assert.Single(result.Items);
        Assert.Equal("Tài liệu kế toán", result.Items[0].ItemName);
        Assert.Equal(5, result.TotalItemsCount);
    }

    [Fact]
    public async Task GetDeclaredStoredItems_WithSearchAndCategory_FiltersLegacyRowsCorrectly()
    {
        await using var db = CreateInMemoryDbContext();
        db.RentalAgreements.Add(new RentalAgreement
        {
            Id = 300,
            AgreementNo = "AGR-300",
            CustomerId = 7,
            FacilityId = 1,
            ReservationId = 30,
            PolicyVersionId = 1,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
            MonthlyRateSnapshot = 1_000_000m,
            DepositSnapshot = 1_000_000m,
            DepositBalance = 1_000_000m,
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        db.StoredItems.AddRange(
            new StoredItem
            {
                Id = 1,
                AgreementId = 300,
                ItemName = "Bàn làm việc gỗ",
                Category = StoredItemCategoryConstants.Furniture,
                LocationNote = "Góc trái dưới cùng",
                Quantity = 1,
                EstimatedValue = 2_000_000m,
                DeclaredAt = DateTimeOffset.UtcNow
            },
            new StoredItem
            {
                Id = 2,
                AgreementId = 300,
                ItemName = "Tủ lạnh mini",
                Category = StoredItemCategoryConstants.Electronics,
                LocationNote = "Kệ trên bên phải",
                Quantity = 1,
                EstimatedValue = 3_000_000m,
                DeclaredAt = DateTimeOffset.UtcNow
            },
            new StoredItem
            {
                Id = 3,
                AgreementId = 300,
                ItemName = "Thùng sách tài liệu",
                Category = StoredItemCategoryConstants.Documents,
                LocationNote = "Góc trái sát cửa",
                Quantity = 3,
                EstimatedValue = 500_000m,
                DeclaredAt = DateTimeOffset.UtcNow
            }
        );

        await db.SaveChangesAsync();
        var service = new CustomerStoredItemService(db);

        var searchResult = await service.GetDeclaredStoredItemsAsync(customerId: 7, agreementId: 300, search: "góc trái");
        Assert.Equal(2, searchResult.Items.Count);
        Assert.All(searchResult.Items, item => Assert.Contains("Góc trái", item.LocationNote));

        var categoryResult = await service.GetDeclaredStoredItemsAsync(customerId: 7, agreementId: 300, category: StoredItemCategoryConstants.Electronics);
        Assert.Single(categoryResult.Items);
        Assert.Equal("Tủ lạnh mini", categoryResult.Items[0].ItemName);

        var combinedResult = await service.GetDeclaredStoredItemsAsync(customerId: 7, agreementId: 300, search: "tủ lạnh", category: StoredItemCategoryConstants.Electronics);
        Assert.Single(combinedResult.Items);
        Assert.Equal(1, combinedResult.TotalItemsCount);
    }
}
