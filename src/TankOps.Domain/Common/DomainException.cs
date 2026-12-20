namespace TankOps.Domain.Common;

/// <summary>
/// 업무 규칙 위반. <see cref="Code"/> 는 업무 규칙 카탈로그(docs/business-rules.md)의 ID(예: BR-01)
/// 또는 일반 검증 코드(VALIDATION, STATE)다.
/// </summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
