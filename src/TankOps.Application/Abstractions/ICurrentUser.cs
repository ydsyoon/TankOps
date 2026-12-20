namespace TankOps.Application.Abstractions;

public interface ICurrentUser
{
    string UserName { get; }

    bool IsInRole(string role);

    /// <summary>화주 조회자(OwnerViewer)면 소속 화주 ID, 아니면 null.</summary>
    int? OwnerScopeId { get; }
}
