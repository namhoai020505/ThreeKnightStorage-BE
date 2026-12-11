using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ThreeKnightStorage.Contracts.Customer.SupportTickets;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class CustomerSupportTicketServiceTests
{
    private ThreeKnightStorageDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    [Fact]
    public async Task CreateTicket_Success_ReturnsSummaryDto()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var facility = new Facility
        {
            Id = 1,
            Code = "FAC-01",
            Name = "Facility 1",
            AddressLine = "123 Street",
            City = "HCM",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = FacilityStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Facilities.Add(facility);
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new CreateSupportTicketRequest(
            FacilityId: 1,
            AgreementId: null,
            StorageUnitId: null,
            Category: TicketCategoryConstants.Access,
            Priority: TicketPriorityConstants.High,
            Subject: "Locked Out",
            Description: "Cannot open door PIN failed",
            Attachments: new List<CreateTicketAttachmentDto>
            {
                new CreateTicketAttachmentDto("photo.jpg", "image/jpeg", 1024, "https://storage.example.com/photo.jpg", null)
            }
        );

        // Act
        var result = await service.CreateTicketAsync(customerId: 100, request);

        // Assert
        Assert.NotNull(result);
        Assert.StartsWith("TCK-", result.TicketNo);
        Assert.Equal(1, result.FacilityId);
        Assert.Equal("FAC-01", result.FacilityName);
        Assert.Equal(TicketCategoryConstants.Access, result.Category);
        Assert.Equal(TicketPriorityConstants.High, result.Priority);
        Assert.Equal("Locked Out", result.Subject);
        Assert.Equal(TicketStatusConstants.Open, result.Status);
        Assert.Equal(TicketDisplayStatusConstants.Reported, result.DisplayStatus);
    }

    [Fact]
    public async Task CreateTicket_FacilityNotFound_ThrowsAppException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var service = new CustomerSupportTicketService(db);
        var request = new CreateSupportTicketRequest(
            FacilityId: 999,
            AgreementId: null,
            StorageUnitId: null,
            Category: TicketCategoryConstants.Access,
            Priority: TicketPriorityConstants.Normal,
            Subject: "Test",
            Description: "Test Desc",
            Attachments: null
        );

        // Act & Assert
        await Assert.ThrowsAsync<AppNotFoundException>(() => service.CreateTicketAsync(customerId: 100, request));
    }

    [Fact]
    public async Task GetCustomerTickets_ReturnsTicketsForCustomer()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        var facility = new Facility
        {
            Id = 1,
            Code = "FAC-01",
            Name = "Facility 1",
            AddressLine = "123 Street",
            City = "HCM",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = FacilityStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Facilities.Add(facility);

        db.SupportTickets.Add(new SupportTicket
        {
            Id = 10,
            TicketNo = "TCK-20260101-0001",
            CustomerId = 100,
            FacilityId = 1,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Issue 1",
            Description = "Desc 1",
            Status = TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow
        });

        db.SupportTickets.Add(new SupportTicket
        {
            Id = 11,
            TicketNo = "TCK-20260101-0002",
            CustomerId = 200, // Different customer
            FacilityId = 1,
            Category = TicketCategoryConstants.Other,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Issue 2",
            Description = "Desc 2",
            Status = TicketStatusConstants.Open,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);

        // Act
        var result = await service.GetCustomerTicketsAsync(customerId: 100);

        // Assert
        Assert.Single(result);
        Assert.Equal(10, result[0].Id);
        Assert.Equal("FAC-01", result[0].FacilityName);
    }

    [Fact]
    public async Task AddMessage_AppendsMessageAndUpdatesStatus()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.SupportTickets.Add(new SupportTicket
        {
            Id = 1,
            TicketNo = "TCK-001",
            CustomerId = 100,
            FacilityId = 1,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Test",
            Description = "Initial",
            Status = TicketStatusConstants.WaitingForCustomer,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new AddTicketMessageRequest("Here is additional info", null);

        // Act
        var result = await service.AddMessageAsync(customerId: 100, ticketId: 1, request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Here is additional info", result.Body);

        var updatedTicket = await db.SupportTickets.FindAsync(1L);
        Assert.NotNull(updatedTicket);
        Assert.Equal(TicketStatusConstants.InProgress, updatedTicket.Status);
    }

    [Fact]
    public async Task ConfirmAndRateTicket_Success_ClosesTicketAndSavesRating()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.SupportTickets.Add(new SupportTicket
        {
            Id = 1,
            TicketNo = "TCK-001",
            CustomerId = 100,
            FacilityId = 1,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Test",
            Description = "Initial",
            Status = TicketStatusConstants.Resolved,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new ConfirmAndRateTicketRequest(Score: 5, Comment: "Great service!");

        // Act
        await service.ConfirmAndRateTicketAsync(customerId: 100, ticketId: 1, request);

        // Assert
        var updatedTicket = await db.SupportTickets.Include(t => t.ServiceRating).FirstOrDefaultAsync(t => t.Id == 1);
        Assert.NotNull(updatedTicket);
        Assert.Equal(TicketStatusConstants.Closed, updatedTicket.Status);
        Assert.NotNull(updatedTicket.ServiceRating);
        Assert.Equal(5, updatedTicket.ServiceRating.Score);
        Assert.Equal("Great service!", updatedTicket.ServiceRating.Comment);
    }

    [Fact]
    public async Task ConfirmAndRateTicket_NotResolved_ThrowsAppException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.SupportTickets.Add(new SupportTicket
        {
            Id = 1,
            TicketNo = "TCK-001",
            CustomerId = 100,
            FacilityId = 1,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Test",
            Description = "Initial",
            Status = TicketStatusConstants.InProgress, // Not resolved
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new ConfirmAndRateTicketRequest(Score: 4, Comment: null);

        // Act & Assert
        await Assert.ThrowsAsync<AppValidationException>(() => service.ConfirmAndRateTicketAsync(customerId: 100, ticketId: 1, request));
    }

    [Fact]
    public async Task CreateTicket_StorageUnitNotBelongToAgreement_ThrowsAppException()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.Facilities.Add(new Facility
        {
            Id = 1,
            Code = "FAC-01",
            Name = "Facility 1",
            AddressLine = "123 Street",
            City = "HCM",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = FacilityStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.RentalAgreements.Add(new RentalAgreement
        {
            Id = 10,
            AgreementNo = "AGR-001",
            CustomerId = 100,
            FacilityId = 1,
            Status = "active",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.StorageUnits.Add(new StorageUnit
        {
            Id = 20,
            FacilityId = 1,
            UnitCode = "U-20",
            PhysicalStatus = "available",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        // Note: No UnitAllocation linking Agreement 10 and Unit 20
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new CreateSupportTicketRequest(
            FacilityId: 1,
            AgreementId: 10,
            StorageUnitId: 20,
            Category: TicketCategoryConstants.Unit,
            Priority: TicketPriorityConstants.Normal,
            Subject: "Issue with unit",
            Description: "Unit door stuck",
            Attachments: null
        );

        // Act & Assert
        await Assert.ThrowsAsync<AppValidationException>(() => service.CreateTicketAsync(customerId: 100, request));
    }

    [Fact]
    public async Task ConfirmAndRateTicket_MissingResolution_SetsDefaultResolutionToPassDbConstraint()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.SupportTickets.Add(new SupportTicket
        {
            Id = 1,
            TicketNo = "TCK-001",
            CustomerId = 100,
            FacilityId = 1,
            Category = TicketCategoryConstants.Access,
            Priority = TicketPriorityConstants.Normal,
            Subject = "Test",
            Description = "Initial",
            Status = TicketStatusConstants.Resolved,
            Resolution = null, // Resolution missing
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new ConfirmAndRateTicketRequest(Score: 5, Comment: "Resolved!");

        // Act
        await service.ConfirmAndRateTicketAsync(customerId: 100, ticketId: 1, request);

        // Assert
        var updatedTicket = await db.SupportTickets.FindAsync(1L);
        Assert.NotNull(updatedTicket);
        Assert.Equal(TicketStatusConstants.Closed, updatedTicket.Status);
        Assert.NotNull(updatedTicket.Resolution);
        Assert.Equal(TicketConstants.DefaultCustomerResolution, updatedTicket.Resolution);
        Assert.NotNull(updatedTicket.ResolvedAt);
    }

    [Fact]
    public async Task CreateTicket_AgreementSelectedWithoutUnit_AutoPopulatesActiveStorageUnitId()
    {
        // Arrange
        await using var db = CreateInMemoryDbContext();
        db.Facilities.Add(new Facility { Id = 1, Code = "F1", Name = "Facility 1", AddressLine = "123 Street", City = "HCM", Timezone = "SE Asia Standard Time", Status = "active" });
        db.RentalAgreements.Add(new RentalAgreement
        {
            Id = 10,
            AgreementNo = "AGR-001",
            CustomerId = 100,
            FacilityId = 1,
            PolicyVersionId = 1,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20)),
            Status = RentalAgreementStatusConstants.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        db.StorageUnits.Add(new StorageUnit { Id = 50, FacilityId = 1, UnitCode = "U-50", UnitTypeId = 1, PhysicalStatus = StorageUnitStatusConstants.Occupied });
        db.UnitAllocations.Add(new UnitAllocation
        {
            Id = 1,
            AgreementId = 10,
            StorageUnitId = 50,
            AllocationKind = "primary",
            Status = AllocationStatusConstants.Active,
            AllocationStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10)),
            AllocationEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(20))
        });
        await db.SaveChangesAsync();

        var service = new CustomerSupportTicketService(db);
        var request = new CreateSupportTicketRequest(
            FacilityId: 1,
            AgreementId: 10,
            StorageUnitId: null,
            Category: TicketCategoryConstants.Access,
            Priority: TicketPriorityConstants.Normal,
            Subject: "Door issue",
            Description: "Door cannot open"
        );

        // Act
        var result = await service.CreateTicketAsync(customerId: 100, request);

        // Assert
        Assert.NotNull(result);
        var created = await db.SupportTickets.FindAsync(result.Id);
        Assert.NotNull(created);
        Assert.Equal(50L, created.StorageUnitId);
    }
}
