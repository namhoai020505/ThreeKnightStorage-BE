using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Customer.Reservations;
using ThreeKnightStorage.Domain.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using ThreeKnightStorage.Middlewares;
using Xunit;

namespace ThreeKnightStorage.Tests;

public sealed class ReservationConcurrencyAndRealtimeTests
{
    private static ThreeKnightStorageDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"RsvConc_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task SeedTwoCustomerSingleUnitAsync(ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var user1 = new User { Id = 101, Email = "u1@test.local", PasswordHash = "x", Status = "active", CreatedAt = now, UpdatedAt = now };
        var user2 = new User { Id = 102, Email = "u2@test.local", PasswordHash = "x", Status = "active", CreatedAt = now, UpdatedAt = now };
        db.Users.AddRange(user1, user2);
        db.CustomerProfiles.AddRange(
            new CustomerProfile { UserId = 101, FullName = "Customer One", User = user1 },
            new CustomerProfile { UserId = 102, FullName = "Customer Two", User = user2 });

        db.Facilities.Add(new Facility
        {
            Id = 1,
            Code = "HCM-01",
            Name = "Kho HCM",
            AddressLine = "123 Le Loi",
            City = "TP.HCM",
            Timezone = TimezoneConstants.DefaultVietnam,
            Status = FacilityStatusConstants.Active,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.UnitTypes.Add(new UnitType
        {
            Id = 1,
            Code = "S-DRY",
            Name = "Small Dry",
            WidthM = 1.5m,
            LengthM = 2m,
            HeightM = 2.5m,
            AreaM2 = 3m,
            VolumeM3 = 7.5m,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.StorageUnits.Add(new StorageUnit
        {
            Id = 10,
            FacilityId = 1,
            UnitTypeId = 1,
            UnitCode = "A-101",
            PhysicalStatus = StorageUnitStatusConstants.Available,
            IsListed = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        db.FacilityRates.Add(new FacilityRate
        {
            Id = 1,
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = 1_000_000m,
            DepositAmount = 1_000_000m,
            BookingFee = 50_000m,
            ValidFrom = today.AddDays(-10),
            ValidTo = null,
            CreatedAt = now
        });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CreateAndCancelReservation_BlocksOverlappingSecondUser_AndDispatchesRealtimeUnitStatusChanges()
    {
        await using var db = CreateDbContext();
        await SeedTwoCustomerSingleUnitAsync(db);

        var dispatched = new List<(long FacilityId, JsonElement Payload)>();
        var realtimeMock = new Mock<IRealtimeNotifier>();
        realtimeMock
            .Setup(r => r.SendUnitStatusChangeAsync(It.IsAny<long>(), It.IsAny<object>()))
            .Callback<long, object>((facId, payload) =>
            {
                dispatched.Add((facId, JsonSerializer.SerializeToElement(payload)));
            })
            .Returns(Task.CompletedTask);

        var rsvOptions = Options.Create(new ReservationSettings { HoldDurationMinutes = 15, HoldGracePeriodMinutes = 0 });
        var svc = new CustomerReservationService(
            db,
            rsvOptions,
            NullLogger<CustomerReservationService>.Instance,
            realtimeNotifier: realtimeMock.Object);

        var startDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        // 1. User 1 reserves unit A-101 -> succeeds and broadcasts UnitStatusChanged (reserved / reservation_hold_created)
        var first = await svc.CreateReservationAsync(101, new CreateReservationRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            StorageUnitId = 10,
            StartDate = startDate,
            DurationMonths = 1,
            IdempotencyKey = "idem-u1"
        });

        Assert.Equal(10, first.UnitId);
        Assert.Single(dispatched);
        Assert.Equal(1, dispatched[0].FacilityId);
        Assert.Equal(StorageUnitStatusConstants.Reserved, dispatched[0].Payload.GetProperty("physicalStatus").GetString());
        Assert.Equal(ReservationRealtimeReasonConstants.HoldCreated, dispatched[0].Payload.GetProperty("reason").GetString());

        // 2. User 2 attempts to reserve the exact same unit A-101 on overlapping dates -> 409 Conflict, no duplicate SignalR event
        var conflictEx = await Assert.ThrowsAsync<AppConflictException>(() =>
            svc.CreateReservationAsync(102, new CreateReservationRequest
            {
                FacilityId = 1,
                UnitTypeId = 1,
                StorageUnitId = 10,
                StartDate = startDate.AddDays(5),
                DurationMonths = 1,
                IdempotencyKey = "idem-u2"
            }));

        Assert.Equal(ReservationErrors.UnitNotAvailable.Code, conflictEx.Error.Code);
        Assert.Single(dispatched);

        // 3. User 1 cancels reservation -> broadcasts UnitStatusChanged (available / reservation_cancelled) and User 2 can now book
        await svc.CancelReservationWithResultAsync(101, first.ReservationId, "Đổi kế hoạch");
        Assert.Equal(2, dispatched.Count);
        Assert.Equal(StorageUnitStatusConstants.Available, dispatched[1].Payload.GetProperty("physicalStatus").GetString());
        Assert.Equal(ReservationRealtimeReasonConstants.Cancelled, dispatched[1].Payload.GetProperty("reason").GetString());

        var second = await svc.CreateReservationAsync(102, new CreateReservationRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            StorageUnitId = 10,
            StartDate = startDate.AddDays(5),
            DurationMonths = 1,
            IdempotencyKey = "idem-u2-retry"
        });

        Assert.Equal(10, second.UnitId);
        Assert.Equal(3, dispatched.Count);
    }

    [Fact]
    public async Task ReleaseExpiredHoldsAsync_DispatchesUnitStatusChangedAvailable_AndAllowsNewBooking()
    {
        await using var db = CreateDbContext();
        await SeedTwoCustomerSingleUnitAsync(db);

        var dispatched = new List<(long FacilityId, JsonElement Payload)>();
        var realtimeMock = new Mock<IRealtimeNotifier>();
        realtimeMock
            .Setup(r => r.SendUnitStatusChangeAsync(It.IsAny<long>(), It.IsAny<object>()))
            .Callback<long, object>((facId, payload) =>
            {
                dispatched.Add((facId, JsonSerializer.SerializeToElement(payload)));
            })
            .Returns(Task.CompletedTask);

        var rsvOptions = Options.Create(new ReservationSettings { HoldDurationMinutes = 15, HoldGracePeriodMinutes = 0 });
        var expirySvc = new ReservationHoldExpiryService(db, rsvOptions, NullLogger<ReservationHoldExpiryService>.Instance, realtimeMock.Object);
        var rsvSvc = new CustomerReservationService(
            db,
            rsvOptions,
            NullLogger<CustomerReservationService>.Instance,
            holdExpiryService: expirySvc,
            realtimeNotifier: realtimeMock.Object);

        var startDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        var held = await rsvSvc.CreateReservationAsync(101, new CreateReservationRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            StorageUnitId = 10,
            StartDate = startDate,
            DurationMonths = 1
        });

        // Simulate hold expiry past 15-minute window
        var entity = await db.Reservations.SingleAsync(r => r.Id == held.ReservationId);
        entity.HoldUntil = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.SaveChangesAsync();

        var releasedCount = await expirySvc.ReleaseExpiredHoldsAsync(respectGracePeriod: false);
        Assert.Equal(1, releasedCount);

        var expiredEvent = Assert.Single(dispatched, e => e.Payload.GetProperty("reason").GetString() == ReservationRealtimeReasonConstants.HoldExpired);
        Assert.Equal(1, expiredEvent.FacilityId);
        Assert.Equal(10, expiredEvent.Payload.GetProperty("unitId").GetInt64());
        Assert.Equal(StorageUnitStatusConstants.Available, expiredEvent.Payload.GetProperty("physicalStatus").GetString());
    }

    [Fact]
    public async Task CreateReservation_WhenRealtimeNotifierThrows_StillCommitsReservationCleanly()
    {
        await using var db = CreateDbContext();
        await SeedTwoCustomerSingleUnitAsync(db);

        var failingRealtime = new Mock<IRealtimeNotifier>();
        failingRealtime
            .Setup(r => r.SendUnitStatusChangeAsync(It.IsAny<long>(), It.IsAny<object>()))
            .ThrowsAsync(new InvalidOperationException("Simulated SignalR transient outage"));

        var svc = new CustomerReservationService(
            db,
            Options.Create(new ReservationSettings { HoldDurationMinutes = 15 }),
            NullLogger<CustomerReservationService>.Instance,
            realtimeNotifier: failingRealtime.Object);

        var result = await svc.CreateReservationAsync(101, new CreateReservationRequest
        {
            FacilityId = 1,
            UnitTypeId = 1,
            StorageUnitId = 10,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1),
            DurationMonths = 1
        });

        Assert.True(result.ReservationId > 0);
        Assert.Equal(StorageUnitStatusConstants.Reserved, (await db.StorageUnits.SingleAsync(u => u.Id == 10)).PhysicalStatus);
    }

    [Theory]
    [InlineData(SqlAllocationErrorCodeConstants.AllocationOverlap, true)]
    [InlineData(SqlAllocationErrorCodeConstants.UnitNotBookable, true)]
    [InlineData(2627, false)]
    [InlineData(547, false)]
    [InlineData(50000, false)]
    public void AppExceptionMiddleware_MapsSqlAllocationTriggerErrorsToConflict409(int sqlErrorNumber, bool shouldMapToConflict)
    {
        var mapped = AppExceptionMiddleware.TryMapSqlErrorNumber(sqlErrorNumber);

        if (shouldMapToConflict)
        {
            Assert.NotNull(mapped);
            Assert.Equal(ErrorType.Conflict, mapped!.Type);
            Assert.Equal(ReservationErrors.UnitNotAvailable.Code, mapped.Code);
        }
        else
        {
            Assert.Null(mapped);
        }
    }
}
