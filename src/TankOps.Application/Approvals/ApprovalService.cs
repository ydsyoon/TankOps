using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Inventory;
using TankOps.Application.Trucking;
using TankOps.Domain.Approvals;
using TankOps.Domain.Common;

namespace TankOps.Application.Approvals;

public sealed record ApprovalDto(long Id, ApprovalKind Kind, string RefKey, string Summary, string RequestedBy, DateTimeOffset RequestedAt, ApprovalStatus Status, string? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote);

/// <summary>
/// 승인함(FR-72): 출하 보류·재고 조정·원장 정정·마감 허용치 초과·수기 계근. 승인은 운영 책임자, 요청자와 달라야 한다(BR-16).
/// 승인과 그 결과 반영(전기 등)은 한 트랜잭션이다.
/// </summary>
public sealed class ApprovalService(IAppDbContext db, IClock clock, ICurrentUser user, InventoryService inventory, TruckingService trucking)
{
    public async Task<IReadOnlyList<ApprovalDto>> ListAsync(ApprovalStatus? status, CancellationToken ct = default)
    {
        user.EnsureRole("승인함을 볼 권한이 없습니다.", Roles.Supervisor, Roles.Admin, Roles.Operator, Roles.WeighClerk);
        var query = db.ApprovalRequests.AsNoTracking().AsQueryable();
        if (status is { } s)
        {
            query = query.Where(a => a.Status == s);
        }

        return await query.OrderByDescending(a => a.Id).Take(300)
            .Select(a => new ApprovalDto(a.Id, a.Kind, a.RefKey, a.Summary, a.RequestedBy, a.RequestedAt, a.Status, a.DecidedBy, a.DecidedAt, a.DecisionNote))
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public Task<int> CountPendingAsync(CancellationToken ct = default) =>
        db.ApprovalRequests.CountAsync(a => a.Status == ApprovalStatus.Pending, ct);

    public async Task ApproveAsync(long id, string note, CancellationToken ct = default)
    {
        user.EnsureRole("승인 권한이 없습니다(운영 책임자).", Roles.Supervisor);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var request = await db.ApprovalRequests.SingleOrDefaultAsync(a => a.Id == id, token).ConfigureAwait(false)
                ?? throw new NotFoundException("승인 요청", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            request.Approve(user.UserName, note, clock.Now);

            switch (request.Kind)
            {
                case ApprovalKind.HeldShipment:
                    await trucking.ApproveHeldAsync(request.RefKey["HOLD:".Length..], user.UserName, note, token).ConfigureAwait(false);
                    break;
                case ApprovalKind.StockAdjustment:
                    await inventory.ApplyAdjustmentAsync(Lookups.FromJson<AdjustmentRequest>(request.Payload), request.RequestedBy, user.UserName, request.Id, token).ConfigureAwait(false);
                    break;
                case ApprovalKind.LedgerCorrection:
                    await inventory.ApplyCorrectionAsync(Lookups.FromJson<InventoryService.CorrectionPayload>(request.Payload), request.RequestedBy, user.UserName, token).ConfigureAwait(false);
                    break;
                case ApprovalKind.ManualWeighing:
                    await trucking.ApplyManualWeighingAsync(Lookups.FromJson<TruckingService.ManualWeighingPayload>(request.Payload), request.RequestedBy, user.UserName, token).ConfigureAwait(false);
                    break;
                case ApprovalKind.CloseOverTolerance:
                    var date = DateOnly.Parse(request.RefKey["CLOSE:".Length..], System.Globalization.CultureInfo.InvariantCulture);
                    var close = await db.DailyCloses.SingleAsync(c => c.BusinessDate == date, token).ConfigureAwait(false);
                    close.ApproveOverTolerance(user.UserName, note);
                    break;
                default:
                    throw new DomainException("STATE", $"처리할 수 없는 승인 유형입니다: {request.Kind}");
            }

            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task RejectAsync(long id, string note, CancellationToken ct = default)
    {
        user.EnsureRole("반려 권한이 없습니다(운영 책임자).", Roles.Supervisor);
        var request = await db.ApprovalRequests.SingleOrDefaultAsync(a => a.Id == id, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("승인 요청", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Reject(user.UserName, note, clock.Now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
