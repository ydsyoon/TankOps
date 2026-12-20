namespace TankOps.Application.Common;

public sealed class NotFoundException(string what, string key) : Exception($"{what}을(를) 찾을 수 없습니다: {key}")
{
    public string What { get; } = what;
    public string Key { get; } = key;
}

public sealed class ForbiddenException(string message) : Exception(message);

/// <summary>동시성 충돌이 재시도 한도 안에 해소되지 않음(BR-01b).</summary>
public sealed class ConcurrencyConflictException(string message, Exception inner) : Exception(message, inner);
