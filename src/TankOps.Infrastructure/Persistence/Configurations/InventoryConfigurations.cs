using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TankOps.Domain.Closing;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Infrastructure.Persistence.Configurations;

internal sealed class OwnerStockConfiguration : IEntityTypeConfiguration<OwnerStock>
{
    public void Configure(EntityTypeBuilder<OwnerStock> b)
    {
        b.ToTable("OwnerStock", "inv", t =>
        {
            t.HasCheckConstraint("CK_OwnerStock_NonNegative", "[BookQty] >= 0 AND [ReservedQty] >= 0 AND [HeldQty] >= 0");
            t.HasCheckConstraint("CK_OwnerStock_Available", "[BookQty] - [ReservedQty] - [HeldQty] >= 0");
        });
        b.HasKey(x => new { x.OwnerId, x.ProductId });
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
        b.Ignore(x => x.Available);
    }
}

internal sealed class InventoryBalanceConfiguration : IEntityTypeConfiguration<InventoryBalance>
{
    public void Configure(EntityTypeBuilder<InventoryBalance> b)
    {
        b.ToTable("InventoryBalance", "inv", t => t.HasCheckConstraint("CK_InventoryBalance_NonNegative", "[Qty] >= 0"));
        b.HasKey(x => new { x.OwnerId, x.TankId });
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
    }
}

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> b)
    {
        b.ToTable("Reservation", "inv", t => t.HasCheckConstraint("CK_Reservation_Consumed", "[ConsumedQty] >= 0 AND [ConsumedQty] <= [Qty]"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsUnicode(false);
        b.HasIndex(x => new { x.OwnerId, x.ProductId }).HasFilter("[Status] = 'Active'");
        b.HasIndex(x => x.OrderId);
        b.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
        b.Ignore(x => x.Remaining);
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> b)
    {
        // 수정·삭제 차단과 마감일 검사는 db/triggers 의 트리거가 담당한다(ADR-0004).
        b.ToTable("LedgerEntry", "inv", t =>
        {
            t.HasTrigger("TR_LedgerEntry_Immutable");
            t.HasTrigger("TR_LedgerEntry_ClosedDate");
            t.HasCheckConstraint("CK_LedgerEntry_NonZero", "[Qty] <> 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.TxnType).HasConversion<string>().HasMaxLength(12).IsUnicode(false);
        b.Property(x => x.RefType).HasMaxLength(30).IsUnicode(false);
        b.Property(x => x.IdempotencyKey).HasMaxLength(80).IsUnicode(false);
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => new { x.OwnerId, x.BusinessDate }).IncludeProperties(x => new { x.Qty, x.MassKg });
        b.HasIndex(x => new { x.TankId, x.BusinessDate });
        b.Property(x => x.PostedBy).HasMaxLength(100);
        b.Property(x => x.ApprovedBy).HasMaxLength(100);
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LedgerEntry>().WithMany().HasForeignKey(x => x.ReversalOfEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DailyCloseConfiguration : IEntityTypeConfiguration<DailyClose>
{
    public void Configure(EntityTypeBuilder<DailyClose> b)
    {
        b.ToTable("DailyClose", "stl");
        b.HasKey(x => x.BusinessDate);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsUnicode(false);
        b.Property(x => x.ClosedBy).HasMaxLength(100);
        b.Property(x => x.RequestedBy).HasMaxLength(100);
        b.Property(x => x.ApprovedBy).HasMaxLength(100);
        b.Property(x => x.HeldReason).HasMaxLength(1000);
        b.OwnsMany(x => x.Lines, l =>
        {
            l.ToTable("CloseLine", "stl");
            l.WithOwner().HasForeignKey("BusinessDate");
            l.HasKey("BusinessDate", nameof(CloseLine.TankId));
            l.Property(x => x.DiffPct).HasPrecision(7, 3);
            l.Property(x => x.TolerancePct).HasPrecision(5, 2);
            l.Ignore(x => x.WithinTolerance);
            l.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
            l.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_lines");
    }
}
