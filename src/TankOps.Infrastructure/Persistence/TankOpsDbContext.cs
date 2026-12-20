using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Approvals;
using TankOps.Domain.Audit;
using TankOps.Domain.Closing;
using TankOps.Domain.Common;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;
using TankOps.Domain.Integration;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;
using TankOps.Domain.Trucking;
using TankOps.Domain.Vessels;
using TankOps.Infrastructure.Identity;

namespace TankOps.Infrastructure.Persistence;

public sealed class TankOpsDbContext(DbContextOptions<TankOpsDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole, string>(options), IAppDbContext
{
    private const int MaxConcurrencyAttempts = 3;

    public DbSet<Owner> Owners => Set<Owner>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Tank> Tanks => Set<Tank>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<OwnerStock> OwnerStocks => Set<OwnerStock>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<DailyClose> DailyCloses => Set<DailyClose>();
    public DbSet<DailyBalance> DailyBalances => Set<DailyBalance>();
    public DbSet<StrappingTable> StrappingTables => Set<StrappingTable>();
    public DbSet<TankGauging> TankGaugings => Set<TankGauging>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<LoadingBay> LoadingBays => Set<LoadingBay>();
    public DbSet<TruckTicket> TruckTickets => Set<TruckTicket>();
    public DbSet<VesselCall> VesselCalls => Set<VesselCall>();
    public DbSet<VesselOperation> VesselOperations => Set<VesselOperation>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<Settlement> Settlements => Set<Settlement>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboundMessage> InboundMessages => Set<InboundMessage>();
    public DbSet<AtgSnapshot> AtgSnapshots => Set<AtgSnapshot>();
    public DbSet<ScaleState> ScaleStates => Set<ScaleState>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity 테이블은 sec 스키마로 모은다.
        foreach (var entity in builder.Model.GetEntityTypes().Where(e => e.ClrType.Namespace?.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal) == true || e.ClrType == typeof(AppUser)))
        {
            entity.SetSchema("sec");
        }

        builder.HasSequence<long>("OrderNoSeq", "ord").StartsAt(1).IncrementsBy(1);
        foreach (var name in Enum.GetNames<SequenceName>())
        {
            builder.HasSequence<long>(name + "Seq", "ops").StartsAt(1).IncrementsBy(1);
        }
        builder.ApplyConfigurationsFromAssembly(typeof(TankOpsDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<StandardVolume>().HaveConversion<StandardVolumeConverter>().HavePrecision(18, 0);
        configurationBuilder.Properties<Mass>().HaveConversion<MassConverter>().HavePrecision(18, 0);
        configurationBuilder.Properties<ObservedVolume>().HaveConversion<ObservedVolumeConverter>().HavePrecision(18, 0);
        configurationBuilder.Properties<string>().HaveMaxLength(200);
    }

    public async Task<long> NextOrderSequenceAsync(CancellationToken cancellationToken = default)
    {
        // SqlQuery 는 하위 쿼리로 감싸므로 NEXT VALUE FOR 를 쓸 수 없다 → 출력 매개변수로 받는다.
        var value = new SqlParameter("@value", System.Data.SqlDbType.BigInt) { Direction = System.Data.ParameterDirection.Output };
        await Database.ExecuteSqlRawAsync("SET @value = NEXT VALUE FOR ord.OrderNoSeq;", [value], cancellationToken).ConfigureAwait(false);
        return (long)value.Value;
    }

    public async Task<long> NextSequenceAsync(SequenceName name, CancellationToken cancellationToken = default)
    {
        var value = new SqlParameter("@value", System.Data.SqlDbType.BigInt) { Direction = System.Data.ParameterDirection.Output };
        // 시퀀스 이름은 enum 에서만 오므로 SQL 주입 위험이 없다.
#pragma warning disable EF1002
        await Database.ExecuteSqlRawAsync($"SET @value = NEXT VALUE FOR ops.[{name}Seq];", [value], cancellationToken).ConfigureAwait(false);
#pragma warning restore EF1002
        return (long)value.Value;
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimOutboxBatchAsync(int maxCount, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        // 잠금 힌트: 다른 Worker 가 잡은 행은 건너뛰고(READPAST), 잡은 행은 트랜잭션 끝까지 잠근다(UPDLOCK, ROWLOCK).
        return await OutboxMessages
            .FromSql($"SELECT TOP ({maxCount}) * FROM itf.OutboxMessage WITH (UPDLOCK, ROWLOCK, READPAST) WHERE Status IN ('Pending','Retrying') AND NextAttemptAt <= {now} ORDER BY NextAttemptAt")
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        // 이미 트랜잭션 안이면(중첩 호출) 그대로 실행한다.
        if (Database.CurrentTransaction is not null)
        {
            return await work(cancellationToken).ConfigureAwait(false);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var strategy = Database.CreateExecutionStrategy();
                return await strategy.ExecuteAsync(async ct =>
                {
                    await using var tx = await Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                    var result = await work(ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                    return result;
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (IsRetryableConflict(ex))
            {
                ChangeTracker.Clear();
                if (attempt >= MaxConcurrencyAttempts)
                {
                    throw new ConcurrencyConflictException("다른 사용자가 같은 재고를 먼저 처리했습니다. 다시 시도하세요.", ex);
                }
            }
            catch
            {
                ChangeTracker.Clear();
                throw;
            }
        }
    }

    /// <summary>rowversion 충돌, 또는 재고 행 동시 생성으로 인한 PK/유니크 위반(재고 행만).</summary>
    private static bool IsRetryableConflict(DbUpdateException ex)
    {
        if (ex is DbUpdateConcurrencyException)
        {
            return true;
        }

        return ex.InnerException is SqlException { Number: 2627 or 2601 } &&
               ex.Entries.All(e => e.Entity is OwnerStock or InventoryBalance or AtgSnapshot or ScaleState);
    }
}
