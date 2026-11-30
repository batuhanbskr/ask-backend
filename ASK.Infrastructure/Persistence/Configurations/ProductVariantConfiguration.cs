using ASK.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ASK.Infrastructure.Persistence.Configurations;

public class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.ToTable("ProductVariants");
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Code).IsRequired().HasMaxLength(100);
        builder.Property(v => v.IntegrationCode).HasMaxLength(200);
        builder.Property(v => v.Barcode).HasMaxLength(100);
        builder.Property(v => v.VariantName).IsRequired().HasMaxLength(100);
        builder.Property(v => v.VariantValue).IsRequired().HasMaxLength(200);
        builder.Property(v => v.Price).HasPrecision(18, 4);
        builder.Property(v => v.DiscountedPrice).HasPrecision(18, 4);
        builder.Property(v => v.Discount).HasPrecision(5, 2);
        builder.Property(v => v.TaxRate).HasPrecision(5, 2);
        builder.Property(v => v.Currency).IsRequired().HasMaxLength(10);

        builder.HasIndex(v => v.ProductId);
        builder.HasIndex(v => v.Code);
        builder.HasIndex(v => v.Status);

        builder.HasOne(v => v.Product)
            .WithMany(p => p.Variants)
            .HasForeignKey(v => v.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
