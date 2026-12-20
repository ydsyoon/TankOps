using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Integration;
using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Application.Inventory;

/// <summary>
/// 파이프라인 입고 실적 수신(FR-81, IF-05). 정유 공정 시스템이 배치 단위 유량계 값(GOV·온도·밀도)을 보내면
/// VCF 환산 후 오더에 전기한다. 배치 ID 가 멱등 키다(BR-17).
/// </summary>
public sealed record PipelineBatchRequest(string BatchId, string OrderNo, string TankCode, decimal GovL, decimal TemperatureC, decimal Density15, DateTimeOffset EndedAt);

public sealed record PipelineBatchResult(long LedgerEntryId, bool AlreadyPosted, decimal GsvL15, decimal MassAirKg, decimal Vcf);

public sealed class PipelineReceiptService(IAppDbContext db, IClock clock, ICurrentUser user, OperationsOptions options, InventoryService inventory, OutboxWriter outbox)
{
    public async Task<PipelineBatchResult> ReceiveAsync(PipelineBatchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        user.EnsureRole("파이프라인 실적 수신 권한이 없습니다.", Roles.Operator, Roles.Admin);
        var key = $"PIPE:{Guard2.NotBlank(request.BatchId, "배치 ID", 60)}";

        return await db.ExecuteInTransactionAsync(async token =>
        {
            var order = await db.OrderByNoAsync(request.OrderNo, token).ConfigureAwait(false);
            if (order.Mode != TransportMode.Pipeline || order.Direction != OrderDirection.Receipt)
            {
                throw new DomainException("VALIDATION", $"오더 {order.OrderNo}는 파이프라인 입고 오더가 아닙니다.");
            }

            var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == order.ProductId, token).ConfigureAwait(false);
            var (gsv, mass, vcf) = VolumeConversion.FromObserved(request.GovL, product.VcfGroup, new Density15(request.Density15), new Temperature(request.TemperatureC));

            if (await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == key, token).ConfigureAwait(false) is { } done)
            {
                return new PipelineBatchResult(done.Id, true, done.Qty.Liters, done.MassKg.Kilograms, vcf.Value);
            }

            var tank = await db.TankByCodeAsync(request.TankCode, token).ConfigureAwait(false);
            tank.StartOperation(TankOperationKind.Receipt, clock.Now);
            var entry = await inventory.PostWorkAsync(order, tank, gsv, mass, key, $"파이프라인 배치 {request.BatchId}", token).ConfigureAwait(false);
            tank.CompleteOperation(clock.Now, options.SettlingTime);

            var owner = await db.Owners.AsNoTracking().SingleAsync(o => o.Id == order.OwnerId, token).ConfigureAwait(false);
            outbox.Add(ErpMessageTypes.Receipt, request.BatchId, new ShipmentMessage(request.BatchId, order.OrderNo, order.ErpOrderNo, clock.BusinessDate, owner.Code, product.Code,
                tank.Code, null, "PIPELINE", request.GovL, request.TemperatureC, request.Density15, vcf.Value, gsv.Liters, mass.Kilograms, null, null, request.EndedAt));
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return new PipelineBatchResult(entry.Id, false, gsv.Liters, mass.Kilograms, vcf.Value);
        }, ct).ConfigureAwait(false);
    }
}
