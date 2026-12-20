namespace TankOps.Domain.Audit;

/// <summary>변경 감사 로그(FR-71, 설계서 §10). 누가·언제·무엇을·전/후 값(JSON).</summary>
public sealed class AuditLog
{
    public long Id { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string UserName { get; private set; } = null!;
    public string EntityType { get; private set; } = null!;
    public string EntityKey { get; private set; } = null!;
    public string Action { get; private set; } = null!;
    public string Changes { get; private set; } = null!;

    private AuditLog() { }

    public static AuditLog Create(DateTimeOffset at, string userName, string entityType, string entityKey, string action, string changesJson) => new()
    {
        At = at,
        UserName = userName,
        EntityType = entityType,
        EntityKey = entityKey.Length > 100 ? entityKey[..100] : entityKey,
        Action = action,
        Changes = changesJson,
    };
}
