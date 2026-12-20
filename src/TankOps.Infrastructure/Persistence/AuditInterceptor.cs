using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TankOps.Application.Abstractions;
using TankOps.Domain.Approvals;
using TankOps.Domain.Audit;
using TankOps.Domain.Closing;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;
using TankOps.Domain.Trucking;
using TankOps.Domain.Vessels;

namespace TankOps.Infrastructure.Persistence;

/// <summary>
/// 감사 로그(FR-71): 기준정보·오더·출하·선박·마감·정산·승인 변경을 같은 SaveChanges 에서 sec.AuditLog 로 남긴다.
/// 원장(LedgerEntry)은 그 자체가 추가 전용 이력이라 대상에서 뺀다. 고빈도 현장 상태(ATG·계근대)도 뺀다.
/// </summary>
internal sealed class AuditInterceptor(IServiceProvider services, IClock clock) : SaveChangesInterceptor
{
    private ICurrentUser? User => services.GetService(typeof(ICurrentUser)) as ICurrentUser;

    private static readonly HashSet<Type> Audited =
    [
        typeof(Owner), typeof(Product), typeof(Tank), typeof(Vehicle), typeof(Driver), typeof(LoadingBay), typeof(StrappingTable),
        typeof(Order), typeof(TruckTicket), typeof(VesselCall), typeof(VesselOperation), typeof(DailyClose),
        typeof(Contract), typeof(Settlement), typeof(ApprovalRequest), typeof(TankGauging),
    ];

    private static readonly string[] KeyProperties = ["Code", "OrderNo", "TicketNo", "PlateNo", "LicenseNo", "ContractNo", "SettlementNo", "CallNo", "RefKey"];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Capture(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var logs = new List<AuditLog>();
        foreach (var entry in context.ChangeTracker.Entries().Where(e => Audited.Contains(e.Entity.GetType())))
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var changes = new Dictionary<string, object?>();
            foreach (var p in entry.Properties.Where(p => p.Metadata.Name != "RowVersion"))
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        if (!p.IsTemporary)
                        {
                            changes[p.Metadata.Name] = Plain(p.CurrentValue);
                        }

                        break;
                    case EntityState.Modified when p.IsModified && !Equals(p.OriginalValue, p.CurrentValue):
                        changes[p.Metadata.Name] = new { from = Plain(p.OriginalValue), to = Plain(p.CurrentValue) };
                        break;
                    case EntityState.Deleted:
                        changes[p.Metadata.Name] = Plain(p.OriginalValue);
                        break;
                }
            }

            if (entry.State == EntityState.Modified && changes.Count == 0)
            {
                continue;
            }

            logs.Add(AuditLog.Create(clock.Now, SafeUserName(), entry.Metadata.ClrType.Name, KeyOf(entry), entry.State.ToString(),
                JsonSerializer.Serialize(changes)));
        }

        if (logs.Count > 0)
        {
            context.Set<AuditLog>().AddRange(logs);
        }
    }

    private string SafeUserName()
    {
        try
        {
            return User?.UserName ?? "system";
        }
        catch (InvalidOperationException)
        {
            return "system";
        }
    }

    private static string KeyOf(EntityEntry entry)
    {
        foreach (var name in KeyProperties)
        {
            if (entry.Metadata.FindProperty(name) is not null && entry.Property(name).CurrentValue is string s)
            {
                return s;
            }
        }

        var key = entry.Metadata.FindPrimaryKey();
        return key is null ? "?" : string.Join("|", key.Properties.Select(p => entry.Property(p.Name).IsTemporary ? "new" : Plain(entry.Property(p.Name).CurrentValue)?.ToString()));
    }

    private static object? Plain(object? value) => value switch
    {
        Domain.Common.StandardVolume v => v.Liters,
        Domain.Common.Mass m => m.Kilograms,
        Domain.Common.ObservedVolume o => o.Liters,
        Enum e => e.ToString(),
        _ => value,
    };
}
