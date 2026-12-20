using Microsoft.EntityFrameworkCore;
using TankOps.Domain.Approvals;
using TankOps.Domain.Audit;
using TankOps.Domain.Closing;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;
using TankOps.Domain.Integration;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;
using TankOps.Domain.Trucking;
using TankOps.Domain.Vessels;

namespace TankOps.Application.Abstractions;

/// <summary>Application 이 쓰는 영속성 포트. 구현은 Infrastructure 의 TankOpsDbContext.</summary>
public interface IAppDbContext
{
    DbSet<Owner> Owners { get; }
    DbSet<Product> Products { get; }
    DbSet<Tank> Tanks { get; }
    DbSet<Order> Orders { get; }
    DbSet<Reservation> Reservations { get; }
    DbSet<OwnerStock> OwnerStocks { get; }
    DbSet<InventoryBalance> InventoryBalances { get; }
    DbSet<LedgerEntry> LedgerEntries { get; }
    DbSet<DailyClose> DailyCloses { get; }
    DbSet<DailyBalance> DailyBalances { get; }
    DbSet<StrappingTable> StrappingTables { get; }
    DbSet<TankGauging> TankGaugings { get; }
    DbSet<Vehicle> Vehicles { get; }
    DbSet<Driver> Drivers { get; }
    DbSet<LoadingBay> LoadingBays { get; }
    DbSet<TruckTicket> TruckTickets { get; }
    DbSet<VesselCall> VesselCalls { get; }
    DbSet<VesselOperation> VesselOperations { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }
    DbSet<Contract> Contracts { get; }
    DbSet<Settlement> Settlements { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<InboundMessage> InboundMessages { get; }
    DbSet<AtgSnapshot> AtgSnapshots { get; }
    DbSet<ScaleState> ScaleStates { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 업무 단위 하나를 DB 트랜잭션으로 실행한다. 일시 오류 재시도(실행 전략)와
    /// 동시성 충돌 재시도(최대 3회, 변경 추적 초기화 후 재실행)를 포함한다.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default);

    /// <summary>다음 오더 일련번호(DB 시퀀스).</summary>
    Task<long> NextOrderSequenceAsync(CancellationToken cancellationToken = default);

    /// <summary>다음 일련번호(DB 시퀀스: 출하표·송장·정산서·입항).</summary>
    Task<long> NextSequenceAsync(SequenceName name, CancellationToken cancellationToken = default);

    /// <summary>
    /// 송신할 Outbox 메시지를 잠그고 가져온다(UPDLOCK, READPAST: 여러 Worker 가 같은 메시지를 집지 않음).
    /// 호출자는 같은 트랜잭션 안에서 상태를 바꾸고 저장한다.
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> ClaimOutboxBatchAsync(int maxCount, DateTimeOffset now, CancellationToken cancellationToken = default);
}

public enum SequenceName
{
    TicketNo,
    WaybillNo,
    SettlementNo,
    VesselCallNo,
}
