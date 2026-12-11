using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Pricing;

/// <summary>
/// Configures the global pricing config table columns and decimal precision.
/// </summary>
public sealed class PricingConfigConfiguration : IEntityTypeConfiguration<PricingConfig>
{
    public void Configure(EntityTypeBuilder<PricingConfig> entity)
    {
        entity.HasKey(e => e.Id).HasName("PK_pricing_configs");
        entity.ToTable("pricing_configs", "core");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.PricePerSquareMeter)
            .HasColumnType("decimal(18, 2)")
            .HasDefaultValue(100m)
            .HasColumnName("price_per_square_meter");
        entity.Property(e => e.UpdatedAt)
            .HasDefaultValueSql("(SYSDATETIMEOFFSET())")
            .HasColumnName("updated_at");
    }
}
