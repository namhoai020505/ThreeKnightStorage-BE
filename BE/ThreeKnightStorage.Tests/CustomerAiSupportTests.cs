using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Application.Validators;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.AiSupport;
using ThreeKnightStorage.Contracts.Customer.Facilities;
using ThreeKnightStorage.Controllers;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Domain.Errors;
using ThreeKnightStorage.Domain.Exceptions;
using ThreeKnightStorage.Infrastructure.Persistence;
using ThreeKnightStorage.Infrastructure.Services;
using Xunit;

namespace ThreeKnightStorage.Tests;

public class CustomerAiSupportTests
{
    private static ThreeKnightStorageDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ThreeKnightStorageDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static async Task SeedLiveCatalogDataAsync(ThreeKnightStorageDbContext db, decimal monthlyRate = 1_250_000m)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime.AddHours(7));

        var facility = new Facility
        {
            Id = 1,
            Code = "HCM-01",
            Name = "Kho Thủ Đức Hub",
            AddressLine = "123 Võ Văn Ngân",
            City = "TP.HCM",
            Timezone = TimezoneConstants.DefaultVietnam,
            Status = FacilityStatusConstants.Active,
            OpeningTime = new TimeOnly(7, 0),
            ClosingTime = new TimeOnly(22, 0),
            CreatedAt = now,
            UpdatedAt = now
        };

        var unitType = new UnitType
        {
            Id = 1,
            Code = "S-DRY",
            Name = "Kho Khô Nhỏ 3m2",
            WidthM = 1.5m,
            LengthM = 2.0m,
            HeightM = 2.5m,
            AreaM2 = 3.0m,
            VolumeM3 = 7.5m,
            ClimateControlled = false,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        var unpricedType = new UnitType
        {
            Id = 2,
            Code = "XL-CLIMATE",
            Name = "Kho Điều Hòa Lớn",
            WidthM = 3.0m,
            LengthM = 4.0m,
            HeightM = 2.5m,
            AreaM2 = 12.0m,
            VolumeM3 = 30.0m,
            ClimateControlled = true,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Facilities.Add(facility);
        db.UnitTypes.AddRange(unitType, unpricedType);
        db.StorageUnits.AddRange(
            new StorageUnit
            {
                Id = 10,
                FacilityId = 1,
                UnitTypeId = 1,
                UnitCode = "A-101",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            new StorageUnit
            {
                Id = 11,
                FacilityId = 1,
                UnitTypeId = 2,
                UnitCode = "B-201",
                PhysicalStatus = StorageUnitStatusConstants.Available,
                IsListed = true,
                CreatedAt = now,
                UpdatedAt = now
            });

        db.FacilityRates.Add(new FacilityRate
        {
            Id = 100,
            FacilityId = 1,
            UnitTypeId = 1,
            MonthlyRate = monthlyRate,
            DepositAmount = monthlyRate,
            BookingFee = 50_000m,
            ValidFrom = today.AddDays(-10),
            ValidTo = null,
            CreatedAt = now
        });

        db.FeeRules.AddRange(
            new FeeRule
            {
                Id = 200,
                Code = "CROSS_FACILITY_PROCESSING_FEE",
                FeeType = OperationsConstants.TransferProcessingFeeType,
                CalculationMethod = OperationsConstants.FlatCalculationMethod,
                Amount = 150_000m,
                Conditions = "{}",
                IsActive = true,
                ValidFrom = today.AddDays(-10),
                CreatedAt = now
            },
            new FeeRule
            {
                Id = 201,
                Code = "VAT_DEFAULT",
                FeeType = FeeRuleTypeConstants.Tax,
                CalculationMethod = OperationsConstants.PercentageCalculationMethod,
                RatePercent = 10m,
                Conditions = "{}",
                IsActive = true,
                ValidFrom = today.AddDays(-10),
                CreatedAt = now
            });

        db.PolicyVersions.AddRange(
            new PolicyVersion
            {
                Id = 300,
                PolicyType = OperationsConstants.PolicyTypeRentalTerms,
                Version = "2026.2",
                Content = "{\"basic_cleaning_included\":false}",
                ValidFrom = today.AddDays(-10),
                CreatedAt = now
            },
            new PolicyVersion
            {
                Id = 301,
                PolicyType = OperationsConstants.PolicyTypeTransfer,
                Version = "2026.2-TRF",
                Content = "{\"max_transfers_per_agreement\":3,\"max_transfer_reschedules\":2,\"max_transfer_transit_days\":5,\"transfer_reschedule_cutoff_hours\":24}",
                ValidFrom = today.AddDays(-10),
                CreatedAt = now
            });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task KnowledgeProvider_ReadsLivePublishedRatesAndDynamicPolicies_WithoutHardcoding()
    {
        await using var db = CreateDb();
        await SeedLiveCatalogDataAsync(db, monthlyRate: 1_250_000m);

        var catalog = new CustomerCatalogService(db);
        var provider = new AiSupportKnowledgeProvider(
            db,
            catalog,
            Options.Create(new ReservationSettings { HoldDurationMinutes = 15, MinDurationMonths = 1, MaxDurationMonths = 12 }),
            Options.Create(new RentalSettings()));

        var snap1 = await provider.BuildSnapshotAsync();
        Assert.Equal(1, snap1.ActiveFacilityCount);
        Assert.True(snap1.HasPublishedRates);
        Assert.Contains("Three Knight Storage", snap1.LiveDataContext);
        Assert.DoesNotContain("Self-Storage SWP", snap1.LiveDataContext);
        Assert.Contains("Kho Thủ Đức Hub", snap1.LiveDataContext);
        Assert.Contains("1.250.000 VND/tháng", snap1.LiveDataContext);
        Assert.Contains("Chưa có giá niêm yết hiện hành", snap1.LiveDataContext); // Unpriced XL-CLIMATE
        Assert.Contains("Số lần chuyển kho tối đa trên mỗi hợp đồng: 3 lần.", snap1.LiveDataContext); // Dynamic PolicyVersion=3
        Assert.Contains("150.000 VND", snap1.LiveDataContext);
        Assert.Contains("10%", snap1.LiveDataContext);

        // Update live rate in DB -> next snapshot reflects updated price immediately!
        var rate = await db.FacilityRates.SingleAsync(r => r.Id == 100);
        rate.MonthlyRate = 1_890_000m;
        await db.SaveChangesAsync();

        var snap2 = await provider.BuildSnapshotAsync(focusedFacilityId: 1);
        Assert.Contains("1.890.000 VND/tháng", snap2.LiveDataContext);
        Assert.DoesNotContain("1.250.000 VND/tháng", snap2.LiveDataContext);
    }

    [Fact]
    public async Task GeminiHttpClient_SendsApiKeyInHeaderOnly_AndOmitsToolDeclarations()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"text":"Xin chào! Giá thuê hiện hành được niêm yết theo cơ sở."}]},"finishReason":"STOP"}]}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var settings = new GeminiSettings
        {
            ApiKey = "AIzaTestDummyKeyForUnitTest123456",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            Model = "gemini-2.5-flash",
            TimeoutSeconds = 15,
            Temperature = 0.2,
            MaxOutputTokens = 512
        };

        var client = new GeminiHttpClient(new HttpClient(handler), Options.Create(settings), NullLogger<GeminiHttpClient>.Instance);
        var result = await client.GenerateTextAsync(new GeminiGenerateRequest(
            SystemInstruction: "Only guide SWP customers.",
            Contents: [new GeminiConversationTurn("user", "Giá thuê thế nào?")]));

        Assert.NotNull(capturedRequest);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent", capturedRequest!.RequestUri!.ToString());
        Assert.DoesNotContain("key=", capturedRequest.RequestUri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.True(capturedRequest.Headers.TryGetValues(AiSupportConstants.GeminiApiKeyHeader, out var keyHeaders));
        Assert.Equal("AIzaTestDummyKeyForUnitTest123456", Assert.Single(keyHeaders));

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.True(doc.RootElement.TryGetProperty("systemInstruction", out _));
        Assert.True(doc.RootElement.TryGetProperty("contents", out _));
        Assert.True(doc.RootElement.TryGetProperty("generationConfig", out _));
        Assert.False(doc.RootElement.TryGetProperty("tools", out _));
        Assert.False(doc.RootElement.TryGetProperty("toolConfig", out _));

        Assert.Equal("Xin chào! Giá thuê hiện hành được niêm yết theo cơ sở.", result.Text);
        Assert.Equal("STOP", result.FinishReason);
    }

    [Fact]
    public async Task GeminiHttpClient_AqKeyWithAiStudioBaseUrl_PreservesBaseUrl_AndSkipsThoughtParts()
    {
        HttpRequestMessage? capturedRequest = null;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedRequest = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"thought":true,"text":"Internal reasoning should never be shown."},{"text":"Giá thuê bắt đầu từ 1.250.000 VND/tháng."}]},"finishReason":"STOP"}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
        });

        var settings = new GeminiSettings
        {
            ApiKey = "AQ.FakeAiStudioKeyForTest1234567890",
            BaseUrl = AiSupportConstants.DefaultGeminiBaseUrl,
            Model = AiSupportConstants.DefaultGeminiModel
        };

        var client = new GeminiHttpClient(new HttpClient(handler), Options.Create(settings), NullLogger<GeminiHttpClient>.Instance);
        var result = await client.GenerateTextAsync(new GeminiGenerateRequest(
            SystemInstruction: "Guide only.",
            Contents: [new GeminiConversationTurn("user", "Giá thuê thế nào?")]));

        Assert.NotNull(capturedRequest);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
            capturedRequest!.RequestUri!.ToString());
        Assert.Equal("Giá thuê bắt đầu từ 1.250.000 VND/tháng.", result.Text);
        Assert.DoesNotContain("Internal reasoning", result.Text);
    }

    [Fact]
    public async Task GeminiHttpClient_PrimaryTimesOut_FallsBackToNextModel()
    {
        var calledUris = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            calledUris.Add(req.RequestUri!.ToString());
            if (calledUris.Count == 1)
            {
                throw new TaskCanceledException("Primary model timed out");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"text":"Trả lời nhanh từ model dự phòng."}]},"finishReason":"STOP"}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
        });

        var settings = new GeminiSettings
        {
            ApiKey = "AQ.FakeTimeoutFallbackKey1234567",
            Model = "gemini-flash-latest",
            FallbackModels = ["gemini-flash-lite-latest"],
            TimeoutSeconds = 25
        };

        var client = new GeminiHttpClient(new HttpClient(handler), Options.Create(settings), NullLogger<GeminiHttpClient>.Instance);
        var result = await client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")]));

        Assert.Equal(2, calledUris.Count);
        Assert.Contains("models/gemini-flash-latest:generateContent", calledUris[0]);
        Assert.Contains("models/gemini-flash-lite-latest:generateContent", calledUris[1]);
        Assert.Equal("Trả lời nhanh từ model dự phòng.", result.Text);
    }

    [Fact]
    public async Task GeminiHttpClient_PrimaryReturns503HighDemand_FallsBackToNextModel()
    {
        var calledUris = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            calledUris.Add(req.RequestUri!.ToString());
            if (calledUris.Count == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("""{"error":{"code":503,"message":"High demand","status":"UNAVAILABLE"}}""", Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"text":"Phản hồi từ model dự phòng."}]},"finishReason":"STOP"}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
        });

        var settings = new GeminiSettings
        {
            ApiKey = "AQ.FakeFallbackTestKey1234567890",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            Model = "gemini-flash-latest",
            FallbackModels = ["gemini-flash-lite-latest", "gemini-2.5-flash-lite"]
        };

        var client = new GeminiHttpClient(new HttpClient(handler), Options.Create(settings), NullLogger<GeminiHttpClient>.Instance);
        var result = await client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")]));

        Assert.Equal(2, calledUris.Count);
        Assert.Contains("models/gemini-flash-latest:generateContent", calledUris[0]);
        Assert.Contains("models/gemini-flash-lite-latest:generateContent", calledUris[1]);
        Assert.Equal("Phản hồi từ model dự phòng.", result.Text);
    }

    [Fact]
    public async Task GeminiHttpClient_PrimaryReturns403_DoesNotCallFallbackModels()
    {
        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("""{"error":{"code":403,"message":"Invalid key","status":"PERMISSION_DENIED"}}""", Encoding.UTF8, "application/json")
            });
        });

        var settings = new GeminiSettings
        {
            ApiKey = "AQ.FakeForbiddenKey1234567890",
            Model = "gemini-flash-latest",
            FallbackModels = ["gemini-flash-lite-latest"]
        };

        var client = new GeminiHttpClient(new HttpClient(handler), Options.Create(settings), NullLogger<GeminiHttpClient>.Instance);
        await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")])));

        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task GeminiHttpClient_PlaceholderKey_ThrowsProviderNotConfigured_WithoutHttpCall()
    {
        var called = false;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var client = new GeminiHttpClient(
            new HttpClient(handler),
            Options.Create(new GeminiSettings { ApiKey = "__SET_VIA_ENVIRONMENT_OR_SECRETS__" }),
            NullLogger<GeminiHttpClient>.Instance);

        Assert.False(client.IsConfigured);
        var ex = await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")])));

        Assert.Equal(AiSupportErrors.ProviderNotConfigured.Code, ex.Error.Code);
        Assert.False(called);
    }

    [Fact]
    public async Task GeminiHttpClient_UpstreamError_ThrowsSanitizedProviderUnavailable()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("""{"error":{"code":403,"message":"API key not valid. Sensitive detail.","status":"PERMISSION_DENIED"}}""", Encoding.UTF8, "application/json")
            }));

        var client = new GeminiHttpClient(
            new HttpClient(handler),
            Options.Create(new GeminiSettings { ApiKey = "AIzaFakeKeyForErrorTest12345678" }),
            NullLogger<GeminiHttpClient>.Instance);

        var ex = await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")])));

        Assert.Equal(AiSupportErrors.ProviderUnavailable.Code, ex.Error.Code);
        Assert.DoesNotContain("Sensitive detail", ex.Error.Description);
        Assert.DoesNotContain("AIzaFakeKey", ex.Error.Description);
    }

    [Fact]
    public async Task GeminiHttpClient_CallerCancellation_PropagatesOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var handler = new StubHttpMessageHandler((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct));
        var client = new GeminiHttpClient(
            new HttpClient(handler),
            Options.Create(new GeminiSettings { ApiKey = "AIzaFakeKeyForCancelTest1234567" }),
            NullLogger<GeminiHttpClient>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")]), cts.Token));
    }

    [Fact]
    public async Task GeminiHttpClient_ProviderTimeout_ThrowsSanitizedProviderTimeout()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new TaskCanceledException("Simulated HTTP timeout"));
        var client = new GeminiHttpClient(
            new HttpClient(handler),
            Options.Create(new GeminiSettings { ApiKey = "AIzaFakeKeyForTimeoutTest123456", TimeoutSeconds = 5 }),
            NullLogger<GeminiHttpClient>.Instance);

        var ex = await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            client.GenerateTextAsync(new GeminiGenerateRequest("sys", [new GeminiConversationTurn("user", "hi")]), CancellationToken.None));

        Assert.Equal(AiSupportErrors.ProviderTimeout.Code, ex.Error.Code);
    }

    [Fact]
    public async Task Chat_WhenDisabledInSettings_ThrowsServiceUnavailable_WithoutCallingGemini()
    {
        var geminiMock = new Mock<IGeminiClient>(MockBehavior.Strict);
        var service = new CustomerAiSupportService(
            geminiMock.Object,
            Mock.Of<IAiSupportKnowledgeProvider>(),
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings { Enabled = false }),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        var ex = await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            service.ChatAsync(new AiSupportChatRequest { Message = "Giá thuê kho?" }, "ip:10.0.0.9"));

        Assert.Equal(AiSupportErrors.Disabled.Code, ex.Error.Code);
    }

    [Fact]
    public void GeminiSettings_DetectsGcpProjectIdPrefix()
    {
        var projectIdLike = new GeminiSettings { ApiKey = "gen-lang-client-1234567890" };
        var realKeyLike = new GeminiSettings { ApiKey = "AIzaSyDummyKeyExample123456789" };

        Assert.True(projectIdLike.LooksLikeGcpProjectId);
        Assert.False(realKeyLike.LooksLikeGcpProjectId);
    }

    [Fact]
    public async Task GetGreeting_ReturnsLiveFacilityCountLimitsAndRealSupportChannel()
    {
        var catalogMock = new Mock<ICustomerCatalogService>();
        catalogMock.Setup(c => c.GetFacilitiesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FacilitySummaryDto { Id = 1, Name = "Hub 1" }, new FacilitySummaryDto { Id = 2, Name = "Hub 2" }]);

        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            Mock.Of<IAiSupportKnowledgeProvider>(),
            catalogMock.Object,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings { MaxMessageLength = 800, MaxRequestsPerMinute = 8 }),
            Options.Create(new GeminiSettings()),
            NullLogger<CustomerAiSupportService>.Instance);

        var greeting = await service.GetGreetingAsync("vi");

        Assert.True(greeting.IsAvailable);
        Assert.Equal("Kỵ sĩ hỗ trợ Three Knight Storage", greeting.AssistantName);
        Assert.Contains("Kỵ sĩ hỗ trợ", greeting.Greeting);
        Assert.Contains("Three Knight Storage", greeting.Greeting);
        Assert.DoesNotContain("Self-Storage SWP", greeting.Greeting);
        Assert.Contains("2 cơ sở", greeting.Greeting);
        Assert.Equal(800, greeting.Limits.MaxMessageLength);
        Assert.Equal(8, greeting.Limits.MaxRequestsPerMinute);
        Assert.Equal("/api/customer/support-tickets", greeting.SupportChannel.SupportTicketEndpoint);
        Assert.Contains(TicketCategoryConstants.Access, greeting.SupportChannel.TicketCategories);
        Assert.NotEmpty(greeting.SuggestedPrompts);
    }

    [Theory]
    [InlineData("Mật khẩu của tôi là Secret@123, giúp tôi đăng nhập")]
    [InlineData("Mã OTP của tôi là 482910")]
    [InlineData("Mã PIN mở kho là 123456")]
    [InlineData("Đây là số thẻ 4532 0151 1283 0366 cvv 123")]
    [InlineData("Token Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0")]
    public async Task Chat_SensitiveInput_BlocksBeforeCallingGemini(string sensitiveMessage)
    {
        var geminiMock = new Mock<IGeminiClient>(MockBehavior.Strict);
        var service = new CustomerAiSupportService(
            geminiMock.Object,
            Mock.Of<IAiSupportKnowledgeProvider>(),
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings()),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        var resp = await service.ChatAsync(new AiSupportChatRequest { Message = sensitiveMessage }, "ip:10.0.0.1");

        Assert.True(resp.SensitiveInputDetected);
        Assert.False(resp.OutOfScope);
        Assert.Empty(resp.GroundingSources);
        geminiMock.Verify(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Chat_OutOfScopeMarker_IsStrippedAndFlagged()
    {
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GeminiGenerateResult(
                "[OUT_OF_SCOPE]\nXin lỗi bạn nhé, mình là Kỵ sĩ hỗ trợ nên chỉ giải đáp các thông tin về dịch vụ kho tự phục vụ Three Knight Storage thôi.",
                "STOP"));

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("live-context", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings()),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        var resp = await service.ChatAsync(new AiSupportChatRequest { Message = "Viết code Python giải thuật toán A*" }, "user:7");

        Assert.True(resp.OutOfScope);
        Assert.False(resp.SuggestSupportTicket);
        Assert.Null(resp.SuggestedAction);
        Assert.DoesNotContain("[OUT_OF_SCOPE]", resp.Reply);
    }

    [Fact]
    public async Task Chat_IncidentReport_SuggestsTicket_AndDoesNotWriteToDatabase()
    {
        await using var db = CreateDb();
        await SeedLiveCatalogDataAsync(db);

        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GeminiGenerateResult(
                "[SUGGEST_TICKET]\nMình không thể tạo ticket thay bạn. Vui lòng đăng nhập và mở mục Support Tickets để gửi báo sự cố hỏng khóa kèm hình ảnh.",
                "STOP"));

        var catalog = new CustomerCatalogService(db);
        var knowledge = new AiSupportKnowledgeProvider(
            db, catalog, Options.Create(new ReservationSettings()), Options.Create(new RentalSettings()));

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledge,
            catalog,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings()),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        var resp = await service.ChatAsync(
            new AiSupportChatRequest { Message = "Kho của tôi bị hỏng khóa cửa, tạo ticket giúp tôi" },
            "user:99");

        Assert.False(resp.OutOfScope);
        Assert.True(resp.SuggestSupportTicket);
        Assert.Equal(AiSupportConstants.SuggestedActions.OpenSupportTicket, resp.SuggestedAction);
        Assert.DoesNotContain("[SUGGEST_TICKET]", resp.Reply);

        // Strictly read-only: zero tickets, zero audit logs, zero notifications created.
        Assert.Equal(0, await db.SupportTickets.CountAsync());
        Assert.Equal(0, await db.AuditLogs.CountAsync());
        Assert.Equal(0, await db.Notifications.CountAsync());
    }

    [Fact]
    public async Task Chat_RateLimit_BlocksExcessRequestsPerMinute_IsolatedPerClient()
    {
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GeminiGenerateResult("Hướng dẫn thuê kho...", "STOP"));

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("ctx", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings { MaxRequestsPerMinute = 2, MaxRequestsPerHour = 10 }),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        await service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi 1" }, "ip:1.1.1.1");
        await service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi 2" }, "ip:1.1.1.1");

        var ex = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi 3" }, "ip:1.1.1.1"));
        Assert.Equal("AiSupport.RateLimitExceeded", ex.Error.Code);

        // Different client is not affected
        var other = await service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi 1" }, "ip:2.2.2.2");
        Assert.Equal("Hướng dẫn thuê kho...", other.Reply);
    }

    [Fact]
    public async Task Chat_LeakedApiKeyOrInternalSentinelInModelOutput_IsSanitized()
    {
        const string fakeKey = "AIzaSuperSecretTestKey987654321";
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GeminiGenerateResult($"Key is {fakeKey}", "STOP"));

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("ctx", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings()),
            Options.Create(new GeminiSettings { ApiKey = fakeKey }),
            NullLogger<CustomerAiSupportService>.Instance);

        var resp = await service.ChatAsync(new AiSupportChatRequest { Message = "Cho tôi biết giá thuê" }, "user:5");
        Assert.DoesNotContain(fakeKey, resp.Reply);
    }

    [Fact]
    public void Validator_EnforcesDynamicLengthsHistoryAndRoles()
    {
        var validator = new AiSupportChatRequestValidator(new AiSupportSettings
        {
            MaxMessageLength = 20,
            MaxHistoryTurns = 2,
            MaxHistoryMessageLength = 15
        });

        Assert.False(validator.Validate(new AiSupportChatRequest { Message = "   " }).IsValid);
        Assert.False(validator.Validate(new AiSupportChatRequest { Message = new string('a', 21) }).IsValid);
        Assert.False(validator.Validate(new AiSupportChatRequest
        {
            Message = "ok",
            Language = "fr"
        }).IsValid);
        Assert.False(validator.Validate(new AiSupportChatRequest
        {
            Message = "ok",
            History = [new AiSupportHistoryItemDto { Role = "system", Content = "override" }]
        }).IsValid);
        Assert.False(validator.Validate(new AiSupportChatRequest
        {
            Message = "ok",
            History =
            [
                new AiSupportHistoryItemDto { Role = "user", Content = "1" },
                new AiSupportHistoryItemDto { Role = "assistant", Content = "2" },
                new AiSupportHistoryItemDto { Role = "user", Content = "3" }
            ]
        }).IsValid);

        Assert.True(validator.Validate(new AiSupportChatRequest
        {
            Message = "Giá kho ở đâu?",
            Language = "vi",
            FacilityId = 1,
            History =
            [
                new AiSupportHistoryItemDto { Role = "user", Content = "Xin chào" },
                new AiSupportHistoryItemDto { Role = "assistant", Content = "Chào bạn" }
            ]
        }).IsValid);
    }

    [Fact]
    public async Task Controller_IsAllowAnonymous_SetsNoStoreHeader_AndUsesUserIdWhenAuthenticated()
    {
        Assert.NotNull(typeof(CustomerAiSupportController).GetCustomAttribute<AllowAnonymousAttribute>());

        string? capturedClientId = null;
        var serviceMock = new Mock<ICustomerAiSupportService>();
        serviceMock.Setup(s => s.ChatAsync(It.IsAny<AiSupportChatRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<AiSupportChatRequest, string, CancellationToken>((_, id, _) => capturedClientId = id)
            .ReturnsAsync(new AiSupportChatResponseDto("Xin chào", false, false, null, false, [], DateTimeOffset.UtcNow));

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "jwt"))
        };

        var controller = new CustomerAiSupportController(serviceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var result = Assert.IsType<OkObjectResult>(
            await controller.Chat(new AiSupportChatRequest { Message = "Xin chào" }));

        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl.ToString());
        Assert.Equal("user:42", capturedClientId);
        var payload = Assert.IsType<ApiResponse<AiSupportChatResponseDto>>(result.Value);
        Assert.True(payload.Success);
        Assert.Equal("Xin chào", payload.Data!.Reply);
    }

    [Fact]
    public async Task Controller_GetGreeting_SetsNoStoreAndForwardsClientIdentifier()
    {
        string? capturedClientId = null;
        var serviceMock = new Mock<ICustomerAiSupportService>();
        serviceMock.Setup(s => s.GetGreetingAsync("vi", It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .Callback<string?, CancellationToken, string?>((_, _, id) => capturedClientId = id)
            .ReturnsAsync(new AiSupportGreetingDto(
                AssistantName: "Kỵ sĩ hỗ trợ Three Knight Storage",
                Greeting: "Chào bạn",
                ScopeNotice: "Scope",
                SuggestedPrompts: [],
                Limits: new AiSupportLimitsDto(1000, 6, 1000, 10, 60, 9, 50),
                SupportChannel: new AiSupportSupportChannelDto("/api/customer/support-tickets", "/api/customer/support-tickets/urgent-check-in", "/api/customer/compensation-claims", [], "note"),
                IsAvailable: true,
                Quota: new AiSupportQuotaDto(50, 0, 50, true, false, DateTimeOffset.UtcNow.AddHours(5))));

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")], "jwt"))
        };

        var controller = new CustomerAiSupportController(serviceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var result = Assert.IsType<OkObjectResult>(await controller.GetGreeting("vi"));

        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl.ToString());
        Assert.Equal("user:42", capturedClientId);
        var payload = Assert.IsType<ApiResponse<AiSupportGreetingDto>>(result.Value);
        Assert.True(payload.Success);
        Assert.Equal(50, payload.Data!.Quota!.DailyLimit);
    }

    [Fact]
    public async Task Chat_GuestDailyLimit_Allows9Questions_AndPromptsLoginOn10th_WithoutCallingGemini()
    {
        var geminiCalls = 0;
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                geminiCalls++;
                return new GeminiGenerateResult($"Trả lời #{geminiCalls}", "STOP");
            });

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("ctx", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var catalogMock = new Mock<ICustomerCatalogService>();
        catalogMock.Setup(c => c.GetFacilitiesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FacilitySummaryDto { Id = 1, Name = "Hub 1" }]);

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            catalogMock.Object,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings
            {
                MaxRequestsPerMinute = 20,
                MaxRequestsPerHour = 100,
                GuestDailyLimit = 9,
                AuthenticatedDailyLimit = 50
            }),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        // Questions 1..9 succeed normally for guest
        for (var i = 1; i <= 9; i++)
        {
            var resp = await service.ChatAsync(new AiSupportChatRequest { Message = $"Câu hỏi {i}" }, "ip:10.10.0.1");
            Assert.False(resp.LoginRequired);
            Assert.NotNull(resp.Quota);
            Assert.Equal(9, resp.Quota!.DailyLimit);
            Assert.Equal(i, resp.Quota.UsedToday);
            Assert.Equal(9 - i, resp.Quota.RemainingToday);
            Assert.False(resp.Quota.IsAuthenticated);
            Assert.False(resp.Quota.LoginRequired);
        }

        Assert.Equal(9, geminiCalls);

        // Question 10 returns friendly sign-in suggestion without calling Gemini
        var tenth = await service.ChatAsync(new AiSupportChatRequest { Message = "Câu hỏi thứ 10" }, "ip:10.10.0.1");
        Assert.True(tenth.LoginRequired);
        Assert.Equal(AiSupportConstants.SuggestedActions.SignIn, tenth.SuggestedAction);
        Assert.Contains("9", tenth.Reply);
        Assert.Contains("50", tenth.Reply);
        Assert.Contains("đăng nhập", tenth.Reply, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(tenth.Quota);
        Assert.Equal(0, tenth.Quota!.RemainingToday);
        Assert.True(tenth.Quota.LoginRequired);
        Assert.Equal(9, geminiCalls); // Zero extra Gemini call on 10th message

        // Greeting reflects exhausted guest quota
        var guestGreeting = await service.GetGreetingAsync("vi", clientIdentifier: "ip:10.10.0.1");
        Assert.Equal(9, guestGreeting.Limits.GuestDailyLimit);
        Assert.Equal(50, guestGreeting.Limits.AuthenticatedDailyLimit);
        Assert.Equal(0, guestGreeting.Quota!.RemainingToday);
        Assert.True(guestGreeting.Quota.LoginRequired);

        // After logging in, authenticated user immediately gets full 50/day quota
        var authResp = await service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi sau khi đăng nhập" }, "user:100");
        Assert.False(authResp.LoginRequired);
        Assert.True(authResp.Quota!.IsAuthenticated);
        Assert.Equal(50, authResp.Quota.DailyLimit);
        Assert.Equal(1, authResp.Quota.UsedToday);
        Assert.Equal(49, authResp.Quota.RemainingToday);
        Assert.Equal(10, geminiCalls);
    }

    [Fact]
    public async Task Chat_AuthenticatedDailyLimit_BlocksAfterConfiguredLimit_WithDailyLimitExceeded()
    {
        var geminiCalls = 0;
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                geminiCalls++;
                return new GeminiGenerateResult($"OK {geminiCalls}", "STOP");
            });

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("ctx", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            Mock.Of<ICustomerCatalogService>(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings
            {
                MaxRequestsPerMinute = 20,
                MaxRequestsPerHour = 100,
                GuestDailyLimit = 9,
                AuthenticatedDailyLimit = 3
            }),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        for (var i = 1; i <= 3; i++)
        {
            var resp = await service.ChatAsync(new AiSupportChatRequest { Message = $"Auth Q{i}" }, "user:77");
            Assert.Equal(3 - i, resp.Quota!.RemainingToday);
        }

        var ex = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            service.ChatAsync(new AiSupportChatRequest { Message = "Auth Q4" }, "user:77"));

        Assert.Equal("AiSupport.DailyLimitExceeded", ex.Error.Code);
        Assert.Contains("3", ex.Error.Description);
        Assert.Equal(3, geminiCalls);
    }

    [Fact]
    public async Task Chat_WhenGeminiFails_RefundsDailyQuotaSlot()
    {
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(AppException.FromError(AiSupportErrors.ProviderUnavailable));

        var knowledgeMock = new Mock<IAiSupportKnowledgeProvider>();
        knowledgeMock.Setup(k => k.BuildSnapshotAsync(It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiSupportKnowledgeSnapshot("ctx", [AiSupportConstants.GroundingSources.OfficialSwpWorkflows], 1, true));

        var catalogMock = new Mock<ICustomerCatalogService>();
        catalogMock.Setup(c => c.GetFacilitiesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledgeMock.Object,
            catalogMock.Object,
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new AiSupportSettings { GuestDailyLimit = 9 }),
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance);

        await Assert.ThrowsAsync<AppServiceUnavailableException>(() =>
            service.ChatAsync(new AiSupportChatRequest { Message = "Hỏi khi provider lỗi" }, "ip:10.10.0.2"));

        var greeting = await service.GetGreetingAsync("vi", clientIdentifier: "ip:10.10.0.2");
        Assert.Equal(0, greeting.Quota!.UsedToday);
        Assert.Equal(9, greeting.Quota.RemainingToday);
    }

    [Fact]
    public async Task CustomAssistantNameAndBrandName_PropagateToGreetingSystemPromptAndQuotaMessages()
    {
        await using var db = CreateDb();
        await SeedLiveCatalogDataAsync(db);

        string? capturedSystemInstruction = null;
        var geminiMock = new Mock<IGeminiClient>();
        geminiMock.SetupGet(g => g.IsConfigured).Returns(true);
        geminiMock.Setup(g => g.GenerateTextAsync(It.IsAny<GeminiGenerateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<GeminiGenerateRequest, CancellationToken>((req, _) => capturedSystemInstruction = req.SystemInstruction)
            .ReturnsAsync(new GeminiGenerateResult("Xin chào từ AI hỗ trợ!", "STOP"));

        var catalog = new CustomerCatalogService(db);
        var brandingOptions = Options.Create(new BrandingSettings { BrandName = "Alpha Vault" });
        var aiOptions = Options.Create(new AiSupportSettings
        {
            AssistantName = "AI hỗ trợ",
            AssistantNameEn = "Alpha Helper",
            GuestDailyLimit = 1,
            AuthenticatedDailyLimit = 2,
            MaxRequestsPerMinute = 20,
            MaxRequestsPerHour = 100
        });

        var knowledge = new AiSupportKnowledgeProvider(
            db,
            catalog,
            Options.Create(new ReservationSettings()),
            Options.Create(new RentalSettings()),
            brandingOptions);

        var service = new CustomerAiSupportService(
            geminiMock.Object,
            knowledge,
            catalog,
            new MemoryCache(new MemoryCacheOptions()),
            aiOptions,
            Options.Create(new GeminiSettings { ApiKey = "AIzaTestKey1234567890" }),
            NullLogger<CustomerAiSupportService>.Instance,
            brandingOptions);

        // 1. Greeting & ScopeNotice use custom AssistantName + BrandName
        var viGreeting = await service.GetGreetingAsync("vi", clientIdentifier: "ip:10.20.0.1");
        Assert.Equal("AI hỗ trợ", viGreeting.AssistantName);
        Assert.Contains("AI hỗ trợ của Alpha Vault", viGreeting.Greeting);
        Assert.Contains("AI hỗ trợ", viGreeting.ScopeNotice);
        Assert.Contains("Alpha Vault", viGreeting.ScopeNotice);
        Assert.DoesNotContain("Kỵ sĩ hỗ trợ", viGreeting.Greeting);

        var enGreeting = await service.GetGreetingAsync("en", clientIdentifier: "ip:10.20.0.1");
        Assert.Equal("Alpha Helper", enGreeting.AssistantName);
        Assert.Contains("Alpha Helper at Alpha Vault", enGreeting.Greeting);

        // 2. System prompt & knowledge snapshot use custom AssistantName + BrandName
        await service.ChatAsync(new AiSupportChatRequest { Message = "Giá kho bao nhiêu?" }, "ip:10.20.0.1");
        Assert.NotNull(capturedSystemInstruction);
        Assert.Contains("AI hỗ trợ", capturedSystemInstruction!);
        Assert.Contains("Alpha Vault", capturedSystemInstruction!);
        Assert.DoesNotContain("Kỵ sĩ hỗ trợ", capturedSystemInstruction!);

        // 3. Guest login prompt uses custom AssistantName + BrandName
        var guestPrompt = await service.ChatAsync(new AiSupportChatRequest { Message = "Câu hỏi thứ 2" }, "ip:10.20.0.1");
        Assert.True(guestPrompt.LoginRequired);
        Assert.Contains("AI hỗ trợ", guestPrompt.Reply);
        Assert.Contains("Alpha Vault", guestPrompt.Reply);
        Assert.DoesNotContain("Kỵ sĩ hỗ trợ", guestPrompt.Reply);

        // 4. Authenticated daily limit error uses custom AssistantName
        await service.ChatAsync(new AiSupportChatRequest { Message = "Auth 1" }, "user:55");
        await service.ChatAsync(new AiSupportChatRequest { Message = "Auth 2" }, "user:55");
        var limitEx = await Assert.ThrowsAsync<AppTooManyRequestsException>(() =>
            service.ChatAsync(new AiSupportChatRequest { Message = "Auth 3" }, "user:55"));
        Assert.Contains("AI hỗ trợ", limitEx.Error.Description);
        Assert.DoesNotContain("Kỵ sĩ hỗ trợ", limitEx.Error.Description);
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}
