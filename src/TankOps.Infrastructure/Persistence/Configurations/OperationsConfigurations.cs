using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TankOps.Domain.Approvals;
using TankOps.Domain.Audit;
using TankOps.Domain.Closing;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;
using TankOps.Domain.Integration;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;
using TankOps.Domain.Trucking;
using TankOps.Domain.Vessels;

namespace TankOps.Infrastructure.Persistence.Configurations;

internal static class Cfg
{
    public static PropertyBuilder<T> Code<T>(this PropertyBuilder<T> p, int length) => p.HasMaxLength(length).IsUnicode(false);

    public static PropertyBuilder<T> AsText<T>(this PropertyBuilder<T> p, int length = 20) => p.HasConversion<string>().HasMaxLength(length).IsUnicode(false);
}

internal sealed class StrappingTableConfiguration : IEntityTypeConfiguration<StrappingTable>
{
    public void Configure(EntityTypeBuilder<StrappingTable> b)
    {
        b.ToTable("StrappingTable", "md");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.TankId, x.Version }).IsUnique();
        b.HasIndex(x => x.TankId).IsUnique().HasFilter("[IsActive] = 1").HasDatabaseName("UX_StrappingTable_Active");
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        b.Ignore(x => x.MinLevelMm);
        b.Ignore(x => x.MaxLevelMm);
        b.OwnsMany(x => x.Rows, r =>
        {
            r.ToTable("StrappingRow", "md");
            r.WithOwner().HasForeignKey("StrappingTableId");
            r.HasKey("StrappingTableId", nameof(StrappingRow.LevelMm));
            r.Property(x => x.LevelMm).ValueGeneratedNever();
            r.Property(x => x.VolumeL).HasPrecision(18, 1);
        });
        b.Navigation(x => x.Rows).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_rows");
    }
}

internal sealed class TankGaugingConfiguration : IEntityTypeConfiguration<TankGauging>
{
    public void Configure(EntityTypeBuilder<TankGauging> b)
    {
        b.ToTable("TankGauging", "inv");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.TankId, x.BusinessDate, x.Purpose });
        b.Property(x => x.Source).AsText(10);
        b.Property(x => x.Purpose).AsText(12);
        b.Property(x => x.TemperatureC).HasPrecision(5, 1);
        b.Property(x => x.Density15).HasPrecision(6, 1);
        b.Property(x => x.Vcf).HasPrecision(6, 5);
        b.Property(x => x.Tov).HasPrecision(18, 0);
        b.Property(x => x.FreeWater).HasPrecision(18, 0);
        b.Property(x => x.Gov).HasPrecision(18, 0);
        b.Property(x => x.MeasuredBy).HasMaxLength(100);
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StrappingTable>().WithMany().HasForeignKey(x => x.StrappingTableId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> b)
    {
        b.ToTable("Vehicle", "md");
        b.HasKey(x => x.Id);
        b.Property(x => x.PlateNo).HasMaxLength(20);
        b.HasIndex(x => x.PlateNo).IsUnique();
        b.Property(x => x.Carrier).HasMaxLength(100);
        b.Property(x => x.MaxGrossKg).HasPrecision(9, 0);
        b.Property(x => x.NominalTareKg).HasPrecision(9, 0);
        b.Property(x => x.CompartmentCapacityL).HasPrecision(9, 0);
        b.OwnsMany(x => x.Permits, p =>
        {
            p.ToTable("VehicleOwner", "md");
            p.WithOwner().HasForeignKey("VehicleId");
            p.HasKey("VehicleId", nameof(VehicleOwnerPermit.OwnerId));
            p.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Navigation(x => x.Permits).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_permits");
    }
}

internal sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> b)
    {
        b.ToTable("Driver", "md");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(50);
        b.Property(x => x.LicenseNo).Code(30);
        b.HasIndex(x => x.LicenseNo).IsUnique();
    }
}

internal sealed class LoadingBayConfiguration : IEntityTypeConfiguration<LoadingBay>
{
    public void Configure(EntityTypeBuilder<LoadingBay> b)
    {
        b.ToTable("LoadingBay", "md");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).Code(10);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.UnitId).IsUnique();
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TruckTicketConfiguration : IEntityTypeConfiguration<TruckTicket>
{
    public void Configure(EntityTypeBuilder<TruckTicket> b)
    {
        b.ToTable("TruckTicket", "trk");
        b.HasKey(x => x.Id);
        b.Property(x => x.TicketNo).Code(20);
        b.HasIndex(x => x.TicketNo).IsUnique();
        b.Property(x => x.BatchId).Code(30);
        b.HasIndex(x => x.BatchId).IsUnique().HasFilter("[BatchId] IS NOT NULL");
        b.Property(x => x.WaybillNo).Code(20);
        b.HasIndex(x => x.WaybillNo).IsUnique().HasFilter("[WaybillNo] IS NOT NULL");
        b.HasIndex(x => new { x.BusinessDate, x.Status });
        b.HasIndex(x => x.VehicleId).IsUnique()
            .HasFilter("[Status] IN ('Arrived','TareWeighed','BayAssigned','Loading','Loaded','GrossWeighed','Verified','Held','Invoiced')").HasDatabaseName("UX_TruckTicket_OpenVehicle");
        b.Property(x => x.Status).AsText(12);
        b.Property(x => x.TareSource).AsText(6);
        b.Property(x => x.GrossSource).AsText(6);
        b.Property(x => x.TareKg).HasPrecision(9, 0);
        b.Property(x => x.GrossKg).HasPrecision(9, 0);
        b.Property(x => x.WeighNetKg).HasPrecision(9, 0);
        b.Property(x => x.BatchGovL).HasPrecision(18, 0);
        b.Property(x => x.BatchTemperatureC).HasPrecision(5, 1);
        b.Property(x => x.BatchDensity15).HasPrecision(6, 1);
        b.Property(x => x.BatchVcf).HasPrecision(6, 5);
        b.Property(x => x.DiffPct).HasPrecision(7, 3);
        b.Property(x => x.ArrivedBy).HasMaxLength(100);
        b.Property(x => x.VerifiedBy).HasMaxLength(100);
        b.Property(x => x.ApprovedBy).HasMaxLength(100);
        b.Property(x => x.HoldReason).HasMaxLength(400);
        b.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LoadingBay>().WithMany().HasForeignKey(x => x.BayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        b.Property<byte[]>("RowVersion").IsRowVersion();
    }
}

internal sealed class VesselCallConfiguration : IEntityTypeConfiguration<VesselCall>
{
    public void Configure(EntityTypeBuilder<VesselCall> b)
    {
        b.ToTable("VesselCall", "vsl", t => t.HasCheckConstraint("CK_VesselCall_Period", "[Etd] > [Eta]"));
        b.HasKey(x => x.Id);
        b.Property(x => x.CallNo).Code(20);
        b.HasIndex(x => x.CallNo).IsUnique();
        b.Property(x => x.VesselName).HasMaxLength(100);
        b.Property(x => x.Berth).Code(10);
        b.HasIndex(x => new { x.Berth, x.Eta });
        b.Property(x => x.Status).AsText(10);
    }
}

internal sealed class VesselOperationConfiguration : IEntityTypeConfiguration<VesselOperation>
{
    public void Configure(EntityTypeBuilder<VesselOperation> b)
    {
        b.ToTable("VesselOperation", "vsl");
        b.HasKey(x => x.Id);
        b.Property(x => x.Direction).AsText(10);
        b.Property(x => x.Status).AsText(10);
        b.Property(x => x.DiffPct).HasPrecision(7, 3);
        b.Property(x => x.FinalizedBy).HasMaxLength(100);
        b.HasOne<VesselCall>().WithMany().HasForeignKey(x => x.VesselCallId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.OwnsMany(x => x.Tanks, t =>
        {
            t.ToTable("VesselOpTank", "vsl");
            t.WithOwner().HasForeignKey("VesselOperationId");
            t.HasKey("VesselOperationId", nameof(VesselOpTank.TankId));
            t.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Navigation(x => x.Tanks).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_tanks");
        b.Property<byte[]>("RowVersion").IsRowVersion();
    }
}

internal sealed class DailyBalanceConfiguration : IEntityTypeConfiguration<DailyBalance>
{
    public void Configure(EntityTypeBuilder<DailyBalance> b)
    {
        b.ToTable("DailyBalance", "stl");
        b.HasKey(x => new { x.BusinessDate, x.OwnerId, x.ProductId });
        b.HasIndex(x => new { x.OwnerId, x.BusinessDate });
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApprovalRequestConfiguration : IEntityTypeConfiguration<ApprovalRequest>
{
    public void Configure(EntityTypeBuilder<ApprovalRequest> b)
    {
        b.ToTable("ApprovalRequest", "ops");
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).AsText(20);
        b.Property(x => x.Status).AsText(10);
        b.Property(x => x.RefKey).Code(60);
        b.HasIndex(x => new { x.Status, x.Kind });
        b.HasIndex(x => x.RefKey).IsUnique().HasFilter("[Status] = 'Pending'").HasDatabaseName("UX_ApprovalRequest_PendingRef");
        b.Property(x => x.Summary).HasMaxLength(400);
        b.Property(x => x.Payload).HasMaxLength(4000);
        b.Property(x => x.RequestedBy).HasMaxLength(100);
        b.Property(x => x.DecidedBy).HasMaxLength(100);
    }
}

internal sealed class ContractConfiguration : IEntityTypeConfiguration<Contract>
{
    public void Configure(EntityTypeBuilder<Contract> b)
    {
        b.ToTable("Contract", "stl", t => t.HasCheckConstraint("CK_Contract_Period", "[ValidTo] >= [ValidFrom]"));
        b.HasKey(x => x.Id);
        b.Property(x => x.ContractNo).Code(20);
        b.HasIndex(x => x.ContractNo).IsUnique();
        b.HasIndex(x => new { x.OwnerId, x.ValidFrom });
        b.Property(x => x.StoragePricePerKlMonth).HasPrecision(12, 2);
        b.Property(x => x.MinStorageFee).HasPrecision(14, 0);
        b.Property(x => x.HandlingPriceTruck).HasPrecision(12, 2);
        b.Property(x => x.HandlingPriceVessel).HasPrecision(12, 2);
        b.Property(x => x.HandlingPricePipeline).HasPrecision(12, 2);
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SettlementConfiguration : IEntityTypeConfiguration<Settlement>
{
    public void Configure(EntityTypeBuilder<Settlement> b)
    {
        b.ToTable("Settlement", "stl");
        b.HasKey(x => x.Id);
        b.Property(x => x.SettlementNo).Code(20);
        b.HasIndex(x => x.SettlementNo).IsUnique();
        b.Property(x => x.YearMonth).HasMaxLength(7).IsUnicode(false).IsFixedLength();
        b.HasIndex(x => new { x.OwnerId, x.YearMonth });
        b.HasIndex(x => new { x.OwnerId, x.YearMonth }).IsUnique().HasFilter("[Status] = 'Draft'").HasDatabaseName("UX_Settlement_OneDraft");
        b.Property(x => x.Status).AsText(10);
        b.Property(x => x.SupplyAmount).HasPrecision(16, 0);
        b.Property(x => x.VatAmount).HasPrecision(16, 0);
        b.Property(x => x.TotalAmount).HasPrecision(16, 0);
        b.Property(x => x.CreatedBy).HasMaxLength(100);
        b.Property(x => x.ConfirmedBy).HasMaxLength(100);
        b.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Settlement>().WithMany().HasForeignKey(x => x.CorrectsSettlementId).OnDelete(DeleteBehavior.Restrict);
        b.OwnsMany(x => x.Lines, l =>
        {
            l.ToTable("SettlementLine", "stl");
            l.WithOwner().HasForeignKey("SettlementId");
            l.HasKey("SettlementId", nameof(SettlementLine.LineNo));
            l.Property(x => x.LineNo).ValueGeneratedNever();
            l.Property(x => x.FeeType).AsText(20);
            l.Property(x => x.Description).HasMaxLength(200);
            l.Property(x => x.BaseQty).HasPrecision(18, 3);
            l.Property(x => x.UnitPrice).HasPrecision(14, 2);
            l.Property(x => x.Amount).HasPrecision(16, 0);
        });
        b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_lines");
        b.Property<byte[]>("RowVersion").IsRowVersion();
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("OutboxMessage", "itf");
        b.HasKey(x => x.Id);
        b.Property(x => x.MessageType).Code(30);
        b.Property(x => x.BusinessKey).Code(80);
        b.HasIndex(x => x.BusinessKey);
        b.Property(x => x.Status).AsText(12);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt }).HasFilter("[Status] IN ('Pending','Retrying')").HasDatabaseName("IX_OutboxMessage_Due");
        b.Property(x => x.Payload).HasMaxLength(-1);
        b.Property(x => x.LastError).HasMaxLength(1000);
    }
}

internal sealed class InboundMessageConfiguration : IEntityTypeConfiguration<InboundMessage>
{
    public void Configure(EntityTypeBuilder<InboundMessage> b)
    {
        b.ToTable("InboundMessage", "itf");
        b.HasKey(x => x.Id);
        b.Property(x => x.Source).Code(20);
        b.Property(x => x.ExternalKey).Code(60);
        b.HasIndex(x => new { x.Source, x.ExternalKey }).IsUnique();
        b.Property(x => x.BodyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        b.Property(x => x.Body).HasMaxLength(-1);
        b.Property(x => x.Result).Code(20);
        b.Property(x => x.ResultRef).Code(40);
    }
}

internal sealed class AtgSnapshotConfiguration : IEntityTypeConfiguration<AtgSnapshot>
{
    public void Configure(EntityTypeBuilder<AtgSnapshot> b)
    {
        b.ToTable("AtgSnapshot", "fld");
        b.HasKey(x => x.TankId);
        b.Property(x => x.TankId).ValueGeneratedNever();
        b.Property(x => x.TemperatureC).HasPrecision(5, 1);
        b.Ignore(x => x.SensorError);
        b.HasOne<Tank>().WithMany().HasForeignKey(x => x.TankId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ScaleStateConfiguration : IEntityTypeConfiguration<ScaleState>
{
    public void Configure(EntityTypeBuilder<ScaleState> b)
    {
        b.ToTable("ScaleState", "fld");
        b.HasKey(x => x.ScaleId);
        b.Property(x => x.ScaleId).Code(10);
        b.Property(x => x.StableKg).HasPrecision(9, 0);
        b.Property(x => x.LastKg).HasPrecision(9, 0);
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLog", "sec");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.At);
        b.HasIndex(x => new { x.EntityType, x.EntityKey });
        b.Property(x => x.UserName).HasMaxLength(100);
        b.Property(x => x.EntityType).Code(50);
        b.Property(x => x.EntityKey).HasMaxLength(100);
        b.Property(x => x.Action).Code(10);
        b.Property(x => x.Changes).HasMaxLength(-1);
    }
}
