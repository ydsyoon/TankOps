using TankOps.Domain.Common;

namespace TankOps.Domain.Integration;

public enum OutboxStatus
{
    Pending = 0,
    Retrying = 1,
    Sent = 2,
    DeadLetter = 9,
}

/// <summary>
/// ERP 송신 대기 메시지(설계서 §8). 업무 트랜잭션과 같은 트랜잭션으로 저장하고, Worker 가 송신한다.
/// 재시도 간격은 interface-spec §2.5(5s, 15s, 45s, 2m, 5m, 15m), 6회 초과 또는 4xx 는 DeadLetter.
/// </summary>
public sealed class OutboxMessage
{
    public static readonly IReadOnlyList<TimeSpan> Backoff =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    public Guid Id { get; private set; }
    public string MessageType { get; private set; } = null!;
    public string BusinessKey { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public OutboxStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public string? LastError { get; private set; }

    private OutboxMessage() { }

    public static OutboxMessage Create(string messageType, string businessKey, string payloadJson, DateTimeOffset now, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        MessageType = Guard.NotBlank(messageType, "메시지 유형", 50),
        BusinessKey = Guard.NotBlank(businessKey, "업무 키", 80),
        Payload = Guard.NotBlank(payloadJson, "본문", int.MaxValue),
        Status = OutboxStatus.Pending,
        CreatedAt = now,
        NextAttemptAt = now,
    };

    public void MarkSent(DateTimeOffset now)
    {
        Attempts++;
        Status = OutboxStatus.Sent;
        SentAt = now;
        LastError = null;
    }

    /// <summary>일시 오류(5xx·시간 초과·연결 실패): 백오프 후 재시도, 한도 초과 시 DeadLetter.</summary>
    public void MarkTransientFailure(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = Truncate(error);
        if (Attempts > Backoff.Count)
        {
            Status = OutboxStatus.DeadLetter;
            return;
        }

        Status = OutboxStatus.Retrying;
        NextAttemptAt = now + Backoff[Attempts - 1];
    }

    /// <summary>영구 오류(400/409/422): 바로 DeadLetter.</summary>
    public void MarkPermanentFailure(string error)
    {
        Attempts++;
        LastError = Truncate(error);
        Status = OutboxStatus.DeadLetter;
    }

    /// <summary>화면에서 원인 확인 후 수동 재전송(FR-60). Idempotency-Key(=Id)는 그대로라 ERP 중복 처리는 없다.</summary>
    public void Resend(DateTimeOffset now)
    {
        if (Status != OutboxStatus.DeadLetter)
        {
            throw new DomainException("STATE", "DeadLetter 메시지만 재전송할 수 있습니다.");
        }

        Status = OutboxStatus.Pending;
        Attempts = 0;
        NextAttemptAt = now;
    }

    private static string Truncate(string error) => error.Length > 1000 ? error[..1000] : error;
}

/// <summary>ERP 수신 이력(IF-01). 같은 ErpOrderNo 재수신 시 본문 해시로 멱등/충돌을 가린다.</summary>
public sealed class InboundMessage
{
    public long Id { get; private set; }
    public string Source { get; private set; } = null!;
    public string ExternalKey { get; private set; } = null!;
    public string BodyHash { get; private set; } = null!;
    public string Body { get; private set; } = null!;
    public DateTimeOffset ReceivedAt { get; private set; }
    public string Result { get; private set; } = null!;
    public string? ResultRef { get; private set; }

    private InboundMessage() { }

    public static InboundMessage Record(string source, string externalKey, string bodyHash, string body, DateTimeOffset now, string result, string? resultRef) => new()
    {
        Source = source,
        ExternalKey = Guard.NotBlank(externalKey, "외부 키", 80),
        BodyHash = bodyHash,
        Body = body,
        ReceivedAt = now,
        Result = result,
        ResultRef = resultRef,
    };
}
