using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> b)
    {
        b.ToTable("Order", "ord", t => t.HasCheckConstraint("CK_Order_Period", "[ValidTo] >= [ValidFrom]"));
        b.HasKey(x => x.Id);
        b.Property(x => x.OrderNo).HasMaxLength(30).IsUnicode(false);
        b.HasIndex(x => x.OrderNo).IsUnique();
        b.Property(x => x.ErpOrderNo).HasMaxLength(40).IsUnicode(false);
        b.HasIndex(x => x.ErpOrderNo).IsUnique().HasFilter("[ErpOrderNo] IS NOT NULL");
        b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(10).IsUnicode(false);
        b.Property(x => x.Mode).HasConversion<string>().HasMaxLength(10).IsUnicode(false);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12).IsUnicode(false);
        b.HasIndex(x => new { x.Status, x.OwnerId });
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
        b.Ignore(x => x.RemainingQty);

        b.OwnsMany(x => x.Allocations, a =>
        {
            a.ToTable("OrderTank", "ord");
            a.WithOwner().HasForeignKey("OrderId");
            a.HasKey("OrderId", nameof(OrderTank.TankId));
            a.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Navigation(x => x.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_allocations");
    }
}
