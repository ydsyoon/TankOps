using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.Integration;

namespace TankOps.Application.Integration;

/// <summary>ERP 메시지 유형(IF-02~04, docs/interface-spec.md §3).</summary>
public static class ErpMessageTypes
{
    public const string Shipment = "Shipment";
    public const string Receipt = "Receipt";
    public const string DailyInventory = "DailyInventory";
    public const string Settlement = "Settlement";
}

public sealed record ShipmentMessage(
    string WorkNo, string OrderNo, string? ErpOrderNo, DateOnly BusinessDate, string OwnerCode, string ProductCode, string TankCode, string? VehicleOrVessel, string Mode,
    decimal? GovL, decimal? TemperatureC, decimal? Density15, decimal? Vcf, decimal GsvL15, decimal MassAirKg, decimal? WeighNetKg, decimal? DocumentQtyL15, DateTimeOffset CompletedAt);

public sealed record DailyInventoryMessage(DateOnly BusinessDate, IReadOnlyList<DailyInventoryLine> Lines);

public sealed record DailyInventoryLine(string OwnerCode, string ProductCode, decimal ClosingL15, decimal ClosingMassKg);

public sealed record SettlementMessage(string SettlementNo, string OwnerCode, string YearMonth, string? CorrectsSettlementNo, decimal Supply, decimal Vat, decimal Total, IReadOnlyList<SettlementMessageLine> Lines);

public sealed record SettlementMessageLine(string FeeType, string Description, decimal BaseQty, decimal UnitPrice, decimal Amount);

/// <summary>업무 트랜잭션 안에서 Outbox 메시지를 추가한다(같은 SaveChanges 로 저장 → 실적과 메시지의 원자성).</summary>
public sealed class OutboxWriter(IAppDbContext db, IClock clock)
{
    public OutboxMessage Add<T>(string messageType, string businessKey, T payload)
    {
        var message = OutboxMessage.Create(messageType, $"{messageType}:{businessKey}", Lookups.Json(payload), clock.Now);
        db.OutboxMessages.Add(message);
        return message;
    }
}

public sealed record OutboxDto(Guid Id, string MessageType, string BusinessKey, OutboxStatus Status, int Attempts, DateTimeOffset CreatedAt, DateTimeOffset NextAttemptAt, DateTimeOffset? SentAt, string? LastError);

public sealed record OutboxDispatchResult(int Sent, int Retrying, int DeadLettered);

/// <summary>Outbox 송신(Worker)·모니터·재송신(FR-63).</summary>
public sealed class OutboxService(IAppDbContext db, IClock clock, ICurrentUser user, IErpClient erp)
{
    /// <summary>
    /// 송신 대상 한 묶음을 처리한다. 메시지마다 잠금(UPDLOCK·READPAST) → 송신 → 결과 기록을 한 트랜잭션으로 한다.
    /// 송신 후 커밋 전에 프로세스가 죽으면 같은 메시지 ID 로 다시 보내므로 ERP 쪽은 Idempotency-Key 로 중복을 걸러야 한다.
    /// </summary>
    public async Task<OutboxDispatchResult> DispatchAsync(int maxCount, CancellationToken ct = default)
    {
        int sent = 0, retrying = 0, dead = 0;
        for (var i = 0; i < maxCount; i++)
        {
            var outcome = await db.ExecuteInTransactionAsync(async token =>
            {
                var batch = await db.ClaimOutboxBatchAsync(1, clock.Now, token).ConfigureAwait(false);
                if (batch.Count == 0)
                {
                    return (OutboxStatus?)null;
                }

                var message = batch[0];
                ErpSendResult result;
                try
                {
                    result = await erp.SendAsync(message.MessageType, message.Id, message.Payload, token).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    result = new ErpSendResult(ErpSendOutcome.Transient, ex.Message);
                }
                catch (TaskCanceledException ex) when (!token.IsCancellationRequested)
                {
                    result = new ErpSendResult(ErpSendOutcome.Transient, "timeout: " + ex.Message);
                }

                switch (result.Outcome)
                {
                    case ErpSendOutcome.Success:
                        message.MarkSent(clock.Now);
                        break;
                    case ErpSendOutcome.Permanent:
                        message.MarkPermanentFailure(result.Error ?? "rejected");
                        break;
                    default:
                        message.MarkTransientFailure(result.Error ?? "transient", clock.Now);
                        break;
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return message.Status;
            }, ct).ConfigureAwait(false);

            switch (outcome)
            {
                case null:
                    return new OutboxDispatchResult(sent, retrying, dead);
                case OutboxStatus.Sent:
                    sent++;
                    break;
                case OutboxStatus.DeadLetter:
                    dead++;
                    break;
                default:
                    retrying++;
                    break;
            }
        }

        return new OutboxDispatchResult(sent, retrying, dead);
    }

    public async Task<IReadOnlyList<OutboxDto>> ListAsync(OutboxStatus? status, CancellationToken ct = default)
    {
        user.EnsureRole("연계 현황을 볼 권한이 없습니다.", Roles.Admin, Roles.Operator, Roles.Accountant, Roles.Supervisor);
        var query = db.OutboxMessages.AsNoTracking().AsQueryable();
        if (status is { } s)
        {
            query = query.Where(m => m.Status == s);
        }

        return await query.OrderByDescending(m => m.CreatedAt).Take(500)
            .Select(m => new OutboxDto(m.Id, m.MessageType, m.BusinessKey, m.Status, m.Attempts, m.CreatedAt, m.NextAttemptAt, m.SentAt, m.LastError))
            .ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>DeadLetter 재송신(관리자, 같은 메시지 ID 유지).</summary>
    public async Task ResendAsync(Guid id, CancellationToken ct = default)
    {
        user.EnsureRole("재송신 권한이 없습니다.", Roles.Admin);
        var message = await db.OutboxMessages.SingleOrDefaultAsync(m => m.Id == id, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("Outbox 메시지", id.ToString());
        message.Resend(clock.Now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>ERP 수신 인증 설정(IF-01). 값은 설정/시크릿으로만 주입한다(기본값 없음).</summary>
public sealed class ErpInboundOptions
{
    /// <summary>API 키의 SHA-256 해시(hex). 운영은 해시만 설정한다.</summary>
    public string? ApiKeySha256 { get; set; }

    /// <summary>개발 편의: 원문 키를 주면 기동 시 해시로 바꾸고 원문은 버린다.</summary>
    public string? ApiKey { get; set; }

    /// <summary>HMAC-SHA256 서명 키.</summary>
    public string? HmacSecret { get; set; }

    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(5);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKeySha256) && !string.IsNullOrWhiteSpace(HmacSecret);

    public ErpInboundOptions Normalize()
    {
        if (string.IsNullOrWhiteSpace(ApiKeySha256) && !string.IsNullOrWhiteSpace(ApiKey))
        {
            ApiKeySha256 = ErpInboundService.Sha256Hex(ApiKey);
        }

        ApiKey = null;
        return this;
    }
}

public enum InboundOutcome
{
    Created,
    Duplicate,
    Conflict,
    Invalid,
    Unauthorized,
}

public sealed record InboundResult(InboundOutcome Outcome, string? OrderNo = null, string? Error = null);

public sealed record ErpOrderRequest(
    string ErpOrderNo, string OwnerCode, string ProductCode, string Direction, string Mode, decimal PlannedQtyL15,
    DateOnly ValidFrom, DateOnly ValidTo, decimal? CustomsClearedQtyL15, string? Remarks);

/// <summary>
/// ERP 오더 수신(IF-01, FR-60). 인증(API 키 해시 + HMAC 서명 + 시각 ±5분) → 같은 ERP 오더번호 재수신 판별
/// (본문 같으면 200 기존 결과, 다르면 409) → 검증 실패 422 → 오더 생성(Draft 후 Submit).
/// </summary>
public sealed class ErpInboundService(IAppDbContext db, IClock clock, ErpInboundOptions options, Orders.OrderService orders)
{
    public const string Source = "ERP";

    public static string Sha256Hex(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string Sign(string secret, string timestamp, string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));

    public InboundResult? Authenticate(string? apiKey, string? timestamp, string? signature, string body)
    {
        if (!options.IsConfigured)
        {
            return new InboundResult(InboundOutcome.Unauthorized, Error: "ERP 수신 인증이 설정되지 않았습니다.");
        }

        if (string.IsNullOrEmpty(apiKey) || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Sha256Hex(apiKey)), Encoding.ASCII.GetBytes(options.ApiKeySha256!.ToLowerInvariant())))
        {
            return new InboundResult(InboundOutcome.Unauthorized, Error: "API 키가 올바르지 않습니다.");
        }

        if (!long.TryParse(timestamp, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var unix)
            || (clock.Now - DateTimeOffset.FromUnixTimeSeconds(unix)).Duration() > options.ClockSkew)
        {
            return new InboundResult(InboundOutcome.Unauthorized, Error: "요청 시각이 허용 범위를 벗어났습니다.");
        }

        var expected = Sign(options.HmacSecret!, timestamp!, body);
        if (string.IsNullOrEmpty(signature) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.ToLowerInvariant())))
        {
            return new InboundResult(InboundOutcome.Unauthorized, Error: "서명이 올바르지 않습니다.");
        }

        return null;
    }

    public async Task<InboundResult> ReceiveOrderAsync(string body, CancellationToken ct = default)
    {
        ErpOrderRequest? request;
        try
        {
            request = Lookups.FromJson<ErpOrderRequest>(body);
        }
        catch (System.Text.Json.JsonException ex)
        {
            return new InboundResult(InboundOutcome.Invalid, Error: "JSON 형식 오류: " + ex.Message);
        }

        if (string.IsNullOrWhiteSpace(request.ErpOrderNo))
        {
            return new InboundResult(InboundOutcome.Invalid, Error: "erpOrderNo 는 필수입니다.");
        }

        var hash = Sha256Hex(body);
        var previous = await db.InboundMessages.AsNoTracking()
            .SingleOrDefaultAsync(m => m.Source == Source && m.ExternalKey == request.ErpOrderNo, ct).ConfigureAwait(false);
        if (previous is not null)
        {
            return previous.BodyHash == hash
                ? new InboundResult(InboundOutcome.Duplicate, previous.ResultRef)
                : new InboundResult(InboundOutcome.Conflict, previous.ResultRef, "같은 ERP 오더번호로 다른 내용이 이미 수신되었습니다. 변경은 취소 후 재전송하세요.");
        }

        if (!Enum.TryParse<Domain.Orders.OrderDirection>(request.Direction, true, out var direction)
            || !Enum.TryParse<Domain.Orders.TransportMode>(request.Mode, true, out var mode))
        {
            return new InboundResult(InboundOutcome.Invalid, Error: "direction(Receipt/Shipment) 또는 mode(Truck/Vessel/Pipeline) 값이 올바르지 않습니다.");
        }

        try
        {
            var orderNo = await orders.CreateFromErpAsync(new Orders.CreateOrderCommand(
                request.OwnerCode, request.ProductCode, direction, mode, request.PlannedQtyL15, request.ValidFrom, request.ValidTo,
                request.CustomsClearedQtyL15, request.ErpOrderNo, request.Remarks), ct).ConfigureAwait(false);
            db.InboundMessages.Add(InboundMessage.Record(Source, request.ErpOrderNo, hash, body, clock.Now, "Created", orderNo));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return new InboundResult(InboundOutcome.Created, orderNo);
        }
        catch (DomainException ex)
        {
            return new InboundResult(InboundOutcome.Invalid, Error: $"[{ex.Code}] {ex.Message}");
        }
        catch (NotFoundException ex)
        {
            return new InboundResult(InboundOutcome.Invalid, Error: ex.Message);
        }
    }
}
