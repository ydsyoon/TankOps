using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TankOps.Domain.MasterData;

namespace TankOps.Infrastructure.Persistence.Configurations;

internal sealed class OwnerConfiguration : IEntityTypeConfiguration<Owner>
{
    public void Configure(EntityTypeBuilder<Owner> b)
    {
        b.ToTable("Owner", "md");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(20).IsUnicode(false);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.BizRegNo).HasMaxLength(10).IsUnicode(false).IsFixedLength();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.ToTable("Product", "md");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(20).IsUnicode(false);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.VcfGroup).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.RefDensity15).HasPrecision(7, 1);
        b.Property(x => x.LossTolerancePct).HasPrecision(5, 2);
    }
}

internal sealed class TankConfiguration : IEntityTypeConfiguration<Tank>
{
    public void Configure(EntityTypeBuilder<Tank> b)
    {
        b.ToTable("Tank", "md", t => t.HasCheckConstraint("CK_Tank_SafeFill", "[SafeFillPct] > 0 AND [SafeFillPct] <= 100"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(20).IsUnicode(false);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.CapacityL).HasPrecision(18, 0);
        b.Property(x => x.SafeFillPct).HasPrecision(5, 2);
        b.Property(x => x.OpState).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
        b.Ignore(x => x.SafeFillLimit);
    }
}
