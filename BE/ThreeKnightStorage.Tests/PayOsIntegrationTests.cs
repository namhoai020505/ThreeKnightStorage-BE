using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Application.Validators;
using ThreeKnightStorage.Contracts.Customer.Payments;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class PayOsIntegrationTests
{
    private const string TestClientId = "test-client-id";
    private const string TestApiKey = "test-api-key";
    private const string TestChecksumKey = "1173034dc865b1727675bcff0824a2a1e3dbb5c18520f3bb69a2f1356f0c2ed2";

    private static ThreeKnightStorageDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase($"PayOsTestDb_{Guid.NewGuid()}")
            .Options;
        return new ThreeKnightStorageDbContext(options);
    }

    private static IOptions<PaymentSettings> CreatePayOsOptions(string defaultProvider = "PayOS") =>
        Options.Create(new PaymentSettings
        {
            DefaultProvider = defaultProvider,
            PayOs = new PayOsConfig
            {
                ClientId = TestClientId,
                ApiKey = TestApiKey,
                ChecksumKey = TestChecksumKey,
                BaseUrl = "https://api-merchant.payos.vn",
                ReturnUrl = "http://localhost:5174/checkout",
                CancelUrl = "http://localhost:5174/checkout",
                InvoicePrefix = "DH"
            }
        });

    private static async Task<(User user, Reservation rsv, Invoice inv)> SeedOpenBookingAsync(ThreeKnightStorageDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = 10, Email = "payos@test.local", PasswordHash = "hash", Status = "active" };
        var profile = new CustomerProfile { UserId = 10, FullName = "PayOS Tester", IdentityNumber = "079200000010" };
        var facility = new Facility
        {
            Id = 1,
            Code = "HCM-TD",
            Name = "Thu Duc",
            AddressLine = "1 Vo Van Ngan",
            City = "Ho Chi Minh",
            Timezone = "Asia/Ho_Chi_Minh",
            Status = "active"
        };
        var unitType = new UnitType
        {
            Id = 1,
            Code = "S",
            Name = "Small Box",
            WidthM = 1,
            LengthM = 1,
            HeightM = 2,
            AreaM2 = 1
        };
        var policy = new PolicyVersion
        {
            Id = 1,
            PolicyType = "rental_terms",
            Version = "2026.1",
            Content = "{}",
            ValidFrom = DateOnly.FromDateTime(now.UtcDateTime)
        };
        var rsv = new Reservation
        {
            Id = 100,
            ReservationCode = "RSV-100",
            CustomerId = 10,
            FacilityId = 1,
            UnitTypeId = 1,
            StartDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)),
            EndDate = DateOnly.FromDateTime(now.UtcDateTime.AddMonths(1).AddDays(1)),
            MonthlyRateSnapshot = 2000m,
            DepositSnapshot = 2000m,
            BookingFeeSnapshot = 0m,
            DiscountSnapshot = 0m,
            QuotedTotal = 4000m,
            Status = ReservationStatusConstants.Pending,
            HoldUntil = now.AddMinutes(15),
            CreatedAt = now,
            UpdatedAt = now
        };
        var inv = new Invoice
        {
            Id = 200,
            InvoiceNo = "INV-202612-00200",
            ReservationId = 100,
            CustomerId = 10,
            IssueDate = DateOnly.FromDateTime(now.UtcDateTime),
            DueDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)),
            Currency = PaymentConstants.CurrencyVnd,
            SubtotalAmount = 4000m,
            DiscountAmount = 0m,
            TaxAmount = 0m,
            TotalAmount = 4000m,
            PaidAmount = 0m,
            Status = InvoiceStatusConstants.Open,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Users.Add(user);
        db.CustomerProfiles.Add(profile);
        db.Facilities.Add(facility);
        db.UnitTypes.Add(unitType);
        db.PolicyVersions.Add(policy);
        db.Reservations.Add(rsv);
        db.Invoices.Add(inv);
        await db.SaveChangesAsync();
        return (user, rsv, inv);
    }

    private static string SignData(JsonElement dataElement, string checksumKey)
    {
        var sorted = dataElement.EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={(p.Value.ValueKind == JsonValueKind.Null ? "" : p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText())}");
        var query = string.Join("&", sorted);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(checksumKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(query))).ToLowerInvariant();
    }

    [Fact]
    public void PayOsGateway_VerifyWebhookSignature_ValidatesAndRejectsTamperedData()
    {
        var gateway = new PayOsGateway(
            new HttpClient(),
            CreatePayOsOptions(),
            NullLogger<PayOsGateway>.Instance);

        const string dataJson = """
        {
          "orderCode": 12345678,
          "amount": 4000,
          "description": "DH200",
          "accountNumber": "12345678",
          "reference": "TF261201001",
          "transactionDateTime": "2026-12-01 23:55:00",
          "currency": "VND",
          "paymentLinkId": "link-abc-123",
          "code": "00",
          "desc": "Thanh cong",
          "counterAccountBankId": null,
          "virtualAccountName": ""
        }
        """;

        using var doc = JsonDocument.Parse(dataJson);
        var signature = SignData(doc.RootElement, TestChecksumKey);

        Assert.True(gateway.VerifyWebhookSignature(doc.RootElement, signature));
        Assert.False(gateway.VerifyWebhookSignature(doc.RootElement, "deadbeef"));

        const string tamperedJson = """
        {
          "orderCode": 12345678,
          "amount": 999999,
          "description": "DH200",
          "accountNumber": "12345678",
          "reference": "TF261201001",
          "transactionDateTime": "2026-12-01 23:55:00",
          "currency": "VND",
          "paymentLinkId": "link-abc-123",
          "code": "00",
          "desc": "Thanh cong",
          "counterAccountBankId": null,
          "virtualAccountName": ""
        }
        """;
        using var tamperedDoc = JsonDocument.Parse(tamperedJson);
        Assert.False(gateway.VerifyWebhookSignature(tamperedDoc.RootElement, signature));

        // Exact PayOS confirm-webhook ping captured from ngrok
        const string realPingJson = """
        {"orderCode":123,"amount":3000,"description":"VQRIO123","accountNumber":"12345678","reference":"TF230204212323","transactionDateTime":"2023-02-04 18:25:00","paymentLinkId":"124c33293c43417ab7879e14c8d9eb18","code":"00","desc":"Thành công","counterAccountBankId":"","counterAccountBankName":"","counterAccountName":"","counterAccountNumber":"","virtualAccountName":"","virtualAccountNumber":"","currency":"VND"}
        """;
        using var pingDoc = JsonDocument.Parse(realPingJson);
        Assert.True(gateway.VerifyWebhookSignature(pingDoc.RootElement, "f853ca04c3b88c2ccc4bc54bcd6566450bc83a423e33e44600f66f8c7f539d44"));
    }

    [Fact]
    public async Task CreateCheckoutAsync_WithPayOs_CreatesAndReusesCachedPaymentLink()
    {
        using var db = CreateInMemoryDb();
        await SeedOpenBookingAsync(db);

        var gatewayMock = new Mock<IPayOsGateway>();
        gatewayMock
            .Setup(g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PayOsCreatePaymentRequest req, CancellationToken _) => new PayOsCreatePaymentResult(
                OrderCode: req.OrderCode,
                PaymentLinkId: "pl-001",
                CheckoutUrl: "https://pay.payos.vn/web/pl-001",
                QrCode: "00020101021238570010A000000727012700069704220113VQRQADZ123456",
                Bin: "970422",
                AccountNumber: "VQRQADZ123456",
                AccountName: "SELF STORAGE TEST",
                Amount: req.Amount,
                Description: req.Description,
                Status: "PENDING"));

        var service = new CustomerPaymentService(
            db,
            Mock.Of<IEmailService>(),
            CreatePayOsOptions(),
            NullLogger<CustomerPaymentService>.Instance,
            payOsGateway: gatewayMock.Object);

        var first = await service.CreateCheckoutAsync(10, new CreateCheckoutRequest
        {
            ReservationId = 100,
            PaymentMethod = PaymentConstants.MethodPayOs
        });

        var second = await service.CreateCheckoutAsync(10, new CreateCheckoutRequest
        {
            ReservationId = 100,
            PaymentMethod = PaymentConstants.MethodPayOs
        });

        Assert.Equal(PaymentConstants.ProviderPayOs, first.Provider);
        Assert.Equal(PaymentConstants.MethodPayOs, first.PaymentMethod);
        Assert.Equal("https://pay.payos.vn/web/pl-001", first.CheckoutUrl);
        Assert.StartsWith("000201", first.QrCode);
        Assert.Equal("MBBank", first.VietQr?.BankCode);
        Assert.Equal(first.PaymentId, second.PaymentId);
        Assert.Equal(first.OrderCode, second.OrderCode);

        gatewayMock.Verify(
            g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessPayOsWebhookAsync_ValidSignature_ConfirmsReservationAndIgnoresReplay()
    {
        using var db = CreateInMemoryDb();
        await SeedOpenBookingAsync(db);

        var realGateway = new PayOsGateway(new HttpClient(), CreatePayOsOptions(), NullLogger<PayOsGateway>.Instance);
        var gatewayMock = new Mock<IPayOsGateway>();
        gatewayMock
            .Setup(g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PayOsCreatePaymentRequest req, CancellationToken _) => new PayOsCreatePaymentResult(
                OrderCode: req.OrderCode,
                PaymentLinkId: "pl-002",
                CheckoutUrl: "https://pay.payos.vn/web/pl-002",
                QrCode: "000201010212...",
                Bin: "970422",
                AccountNumber: "VQRQADZ999",
                AccountName: "SELF STORAGE TEST",
                Amount: req.Amount,
                Description: req.Description,
                Status: "PENDING"));
        gatewayMock
            .Setup(g => g.VerifyWebhookSignature(It.IsAny<JsonElement>(), It.IsAny<string>()))
            .Returns((JsonElement data, string sig) => realGateway.VerifyWebhookSignature(data, sig));

        var service = new CustomerPaymentService(
            db,
            Mock.Of<IEmailService>(),
            CreatePayOsOptions(),
            NullLogger<CustomerPaymentService>.Instance,
            payOsGateway: gatewayMock.Object);

        var checkout = await service.CreateCheckoutAsync(10, new CreateCheckoutRequest
        {
            ReservationId = 100,
            PaymentMethod = PaymentConstants.MethodPayOs
        });

        var dataJson = $$"""
        {
          "orderCode": {{checkout.OrderCode}},
          "amount": 4000,
          "description": "DH200",
          "accountNumber": "VQRQADZ999",
          "reference": "FT2633500123",
          "transactionDateTime": "2026-12-01 23:56:00",
          "currency": "VND",
          "paymentLinkId": "pl-002",
          "code": "00",
          "desc": "success"
        }
        """;
        using var dataDoc = JsonDocument.Parse(dataJson);
        var signature = SignData(dataDoc.RootElement, TestChecksumKey);

        var webhookJson = $$"""
        {
          "code": "00",
          "desc": "success",
          "success": true,
          "data": {{dataJson}},
          "signature": "{{signature}}"
        }
        """;
        using var webhookDoc = JsonDocument.Parse(webhookJson);

        var firstResult = await service.ProcessPayOsWebhookAsync(webhookDoc.RootElement);
        Assert.True(firstResult.Processed);
        Assert.Equal("confirmed_full", firstResult.Action);
        Assert.Equal(200L, firstResult.InvoiceId);
        Assert.Equal(100L, firstResult.ReservationId);

        var updatedInv = await db.Invoices.FindAsync(200L);
        var updatedRsv = await db.Reservations.FindAsync(100L);
        var updatedPay = await db.Payments.FindAsync(checkout.PaymentId);
        Assert.Equal(InvoiceStatusConstants.Paid, updatedInv?.Status);
        Assert.Equal(ReservationStatusConstants.Confirmed, updatedRsv?.Status);
        Assert.Equal(PaymentConstants.StatusSucceeded, updatedPay?.Status);
        Assert.Equal("FT2633500123", updatedPay?.ProviderTransactionId);

        var replayResult = await service.ProcessPayOsWebhookAsync(webhookDoc.RootElement);
        Assert.True(replayResult.Processed);
        Assert.Equal("duplicate_ignored", replayResult.Action);
    }

    [Fact]
    public async Task GetPaymentStatusAsync_PendingPayOs_SyncsWhenPayOsReportsPaid()
    {
        using var db = CreateInMemoryDb();
        await SeedOpenBookingAsync(db);

        var gatewayMock = new Mock<IPayOsGateway>();
        gatewayMock
            .Setup(g => g.CreatePaymentLinkAsync(It.IsAny<PayOsCreatePaymentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PayOsCreatePaymentRequest req, CancellationToken _) => new PayOsCreatePaymentResult(
                OrderCode: req.OrderCode,
                PaymentLinkId: "pl-003",
                CheckoutUrl: "https://pay.payos.vn/web/pl-003",
                QrCode: "000201010212...",
                Bin: "970422",
                AccountNumber: "VQRQADZ777",
                AccountName: "SELF STORAGE TEST",
                Amount: req.Amount,
                Description: req.Description,
                Status: "PENDING"));
        gatewayMock
            .Setup(g => g.GetPaymentLinkInfoAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((long ord, CancellationToken _) => new PayOsPaymentLinkInfo(
                OrderCode: ord,
                PaymentLinkId: "pl-003",
                Amount: 4000,
                AmountPaid: 4000,
                AmountRemaining: 0,
                Status: "PAID",
                Transactions: [new PayOsTransactionInfo("FT2633500999", 4000, "VQRQADZ777", "DH200", "2026-12-01 23:58:00")]));

        var service = new CustomerPaymentService(
            db,
            Mock.Of<IEmailService>(),
            CreatePayOsOptions(),
            NullLogger<CustomerPaymentService>.Instance,
            payOsGateway: gatewayMock.Object);

        var checkout = await service.CreateCheckoutAsync(10, new CreateCheckoutRequest
        {
            ReservationId = 100,
            PaymentMethod = PaymentConstants.MethodPayOs
        });

        var status = await service.GetPaymentStatusAsync(10, checkout.PaymentId);
        Assert.Equal(PaymentConstants.StatusSucceeded, status.PaymentStatus);
        Assert.Equal(InvoiceStatusConstants.Paid, status.InvoiceStatus);
        Assert.Equal(ReservationStatusConstants.Confirmed, status.ReservationStatus);
    }

    [Fact]
    public async Task WebhooksV1Controller_PayOsWebhook_EnforcesSecurityAndAllowsTestPing()
    {
        var paymentServiceMock = new Mock<ICustomerPaymentService>();
        using var sampleDoc = JsonDocument.Parse("""{"code":"00","desc":"success","success":true,"data":{"orderCode":123},"signature":"bad"}""");

        // 1. Unconfigured -> 503
        var unconfiguredCtrl = new WebhooksV1Controller(
            paymentServiceMock.Object,
            Options.Create(new PaymentSettings()),
            NullLogger<WebhooksV1Controller>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var res503 = await unconfiguredCtrl.PayOsWebhook(sampleDoc.RootElement, CancellationToken.None);
        var obj503 = Assert.IsType<ObjectResult>(res503);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, obj503.StatusCode);

        // 2. Invalid signature -> 401
        paymentServiceMock
            .Setup(s => s.ProcessPayOsWebhookAsync(It.IsAny<JsonElement>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PayOsWebhookResultDto { Processed = false, Action = "invalid_signature" });

        var configuredCtrl = new WebhooksV1Controller(
            paymentServiceMock.Object,
            CreatePayOsOptions(),
            NullLogger<WebhooksV1Controller>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var res401 = await configuredCtrl.PayOsWebhook(sampleDoc.RootElement, CancellationToken.None);
        Assert.IsType<UnauthorizedObjectResult>(res401);

        // 3. Valid test ping (unmatched_ignored) -> 200 OK
        paymentServiceMock
            .Setup(s => s.ProcessPayOsWebhookAsync(It.IsAny<JsonElement>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PayOsWebhookResultDto { Processed = false, Action = "unmatched_ignored", OrderCode = 123 });
        var res200 = await configuredCtrl.PayOsWebhook(sampleDoc.RootElement, CancellationToken.None);
        Assert.IsType<OkObjectResult>(res200);
    }

    [Fact]
    public void CreateCheckoutRequestValidator_AcceptsPayOsAndBankTransfer()
    {
        var validator = new CreateCheckoutRequestValidator();
        Assert.True(validator.Validate(new CreateCheckoutRequest { ReservationId = 1, PaymentMethod = "payos" }).IsValid);
        Assert.True(validator.Validate(new CreateCheckoutRequest { ReservationId = 1, PaymentMethod = "bank_transfer" }).IsValid);
        Assert.False(validator.Validate(new CreateCheckoutRequest { ReservationId = 1, PaymentMethod = "invalid_method" }).IsValid);
    }
}
