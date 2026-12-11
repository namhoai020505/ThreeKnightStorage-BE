using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ThreeKnightStorage.Domain.Entities;

namespace ThreeKnightStorage.Infrastructure.Persistence.Configurations.Pricing;

/// <summary>
/// Configures the storage categories table columns and decimal precision.
/// </summary>
public sealed class StorageCategoryConfiguration : IEntityTypeConfiguration<StorageCategory>
{
    public void Configure(EntityTypeBuilder<StorageCategory> entity)
    {
        entity.HasKey(e => e.Id).HasName("PK_storage_categories");
        entity.ToTable("storage_categories", "core");

        entity.Property(e => e.Id).HasColumnName("id");
        entity.Property(e => e.Name).HasMaxLength(100).HasColumnName("name");
        entity.Property(e => e.SurchargeAmount)
            .HasColumnType("decimal(18, 2)")
            .HasDefaultValue(0m)
            .HasColumnName("surcharge_amount");
        entity.Property(e => e.IsActive)
            .HasDefaultValue(true)
            .HasColumnName("is_active");
        entity.Property(e => e.CreatedAt)
            .HasDefaultValueSql("(SYSDATETIMEOFFSET())")
            .HasColumnName("created_at");
    }
}
