using TankOps.Application.Abstractions;

namespace TankOps.Worker;

/// <summary>Worker 의 실행 주체. 현장 어댑터·Outbox·마감 계측이 시스템 권한으로 동작한다(감사 로그에 "system:worker").</summary>
internal sealed class SystemUser : ICurrentUser
{
    public string UserName => "system:worker";

    public bool IsInRole(string role) => role is not Application.Common.Roles.OwnerViewer;

    public int? OwnerScopeId => null;
}
