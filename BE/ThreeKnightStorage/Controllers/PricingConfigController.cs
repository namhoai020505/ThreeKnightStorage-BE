using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ThreeKnightStorage.Application.Settings;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Domain.Constants;
using ThreeKnightStorage.Domain.Entities;
using ThreeKnightStorage.Infrastructure.Persistence;

namespace ThreeKnightStorage.Controllers;

[ApiController]
public sealed class PricingConfigController(
    ThreeKnightStorageDbContext dbContext,
    IOptions<PricingDefaultsSettings>? pricingDefaultsOptions = null) : ControllerBase
{
    private readonly PricingDefaultsSettings _pricingDefaults = pricingDefaultsOptions?.Value ?? new PricingDefaultsSettings();

    public sealed record UpdatePricingConfigRequest(decimal PricePerSquareMeter);
    public sealed record UpsertStorageCategoryRequest(string Name, decimal SurchargeAmount, bool IsActive = true);

    [HttpGet("api/v1/pricing-config")]
    [HttpGet("api/v1/admin/pricing-config")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPricingConfig(CancellationToken ct)
    {
        var config = await dbContext.PricingConfigs.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (config == null)
        {
            config = new PricingConfig
            {
                PricePerSquareMeter = Math.Max(0m, _pricingDefaults.DefaultPricePerSquareMeter),
                UpdatedAt = DateTimeOffset.UtcNow
            };
            if (_pricingDefaults.AutoSeedWhenEmpty)
            {
                dbContext.PricingConfigs.Add(config);
                await dbContext.SaveChangesAsync(ct);
            }
        }

        var categories = await dbContext.StorageCategories.OrderBy(x => x.Id).ToListAsync(ct);
        if (categories.Count == 0 && _pricingDefaults.AutoSeedWhenEmpty && _pricingDefaults.DefaultCategories.Count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            var defaultCategories = _pricingDefaults.DefaultCategories
                .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .Select(c => new StorageCategory
                {
                    Name = c.Name.Trim(),
                    SurchargeAmount = Math.Max(0m, c.SurchargeAmount),
                    IsActive = c.IsActive,
                    CreatedAt = now
                })
                .ToList();

            if (defaultCategories.Count > 0)
            {
                dbContext.StorageCategories.AddRange(defaultCategories);
                await dbContext.SaveChangesAsync(ct);
                categories = defaultCategories;
            }
        }

        return Ok(ApiResponse<object>.Ok(new
        {
            pricePerSquareMeter = config.PricePerSquareMeter,
            updatedAt = config.UpdatedAt,
            categories = categories.Select(c => new
            {
                id = c.Id,
                name = c.Name,
                surchargeAmount = c.SurchargeAmount,
                isActive = c.IsActive
            })
        }, "Pricing config retrieved successfully."));
    }

    [HttpPut("api/v1/pricing-config")]
    [HttpPut("api/v1/admin/pricing-config")]
    [Authorize(Roles = RoleConstants.OperationsOrManager)]
    public async Task<IActionResult> UpdatePricingConfig([FromBody] UpdatePricingConfigRequest request, CancellationToken ct)
    {
        if (request.PricePerSquareMeter < 0)
            return BadRequest(ApiResponse.Fail("PricePerSquareMeter must be >= 0."));

        var config = await dbContext.PricingConfigs.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (config == null)
        {
            config = new PricingConfig
            {
                PricePerSquareMeter = request.PricePerSquareMeter,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            dbContext.PricingConfigs.Add(config);
        }
        else
        {
            config.PricePerSquareMeter = request.PricePerSquareMeter;
            config.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new
        {
            pricePerSquareMeter = config.PricePerSquareMeter,
            updatedAt = config.UpdatedAt
        }, "Pricing config updated successfully."));
    }

    [HttpPost("api/v1/admin/storage-categories")]
    [HttpPost("api/v1/storage-categories")]
    [Authorize(Roles = RoleConstants.OperationsOrManager)]
    public async Task<IActionResult> CreateCategory([FromBody] UpsertStorageCategoryRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return BadRequest(ApiResponse.Fail("Category name is required."));

        var exists = await dbContext.StorageCategories.AnyAsync(c => c.Name.ToLower() == name.ToLower(), ct);
        if (exists)
            return Conflict(ApiResponse.Fail("Category name already exists."));

        var cat = new StorageCategory
        {
            Name = name,
            SurchargeAmount = request.SurchargeAmount,
            IsActive = request.IsActive,
            CreatedAt = DateTimeOffset.UtcNow
        };
        dbContext.StorageCategories.Add(cat);
        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(cat, "Storage category created successfully."));
    }

    [HttpPut("api/v1/admin/storage-categories/{id:long}")]
    [HttpPut("api/v1/storage-categories/{id:long}")]
    [Authorize(Roles = RoleConstants.OperationsOrManager)]
    public async Task<IActionResult> UpdateCategory(long id, [FromBody] UpsertStorageCategoryRequest request, CancellationToken ct)
    {
        var cat = await dbContext.StorageCategories.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cat == null)
            return NotFound(ApiResponse.Fail("Storage category not found."));

        if (!string.IsNullOrWhiteSpace(request.Name))
            cat.Name = request.Name.Trim();
        cat.SurchargeAmount = request.SurchargeAmount;
        cat.IsActive = request.IsActive;

        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(cat, "Storage category updated successfully."));
    }

    [HttpDelete("api/v1/admin/storage-categories/{id:long}")]
    [HttpDelete("api/v1/storage-categories/{id:long}")]
    [Authorize(Roles = RoleConstants.OperationsOrManager)]
    public async Task<IActionResult> DeleteCategory(long id, CancellationToken ct)
    {
        var cat = await dbContext.StorageCategories.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cat == null)
            return NotFound(ApiResponse.Fail("Storage category not found."));

        dbContext.StorageCategories.Remove(cat);
        await dbContext.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { id }, "Storage category deleted successfully."));
    }
}
