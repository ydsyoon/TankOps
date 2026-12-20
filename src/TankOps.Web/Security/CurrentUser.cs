using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using TankOps.Application.Abstractions;

namespace TankOps.Web.Security;

public static class AppClaims
{
    public const string OwnerId = "tankops:owner_id";
    public const string DisplayName = "tankops:display_name";
}

/// <summary>
/// 현재 사용자. HTTP 요청(API·정적 렌더링)은 HttpContext.User, Blazor 대화형 회로는
/// <see cref="UserCircuitHandler"/> 가 넣어 준 사용자를 쓴다(회로에는 HttpContext 가 없다).
/// </summary>
public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor, IServiceProvider services) : ICurrentUser
{
    private ClaimsPrincipal? _circuitUser;

    private ClaimsPrincipal Principal =>
        _circuitUser ?? httpContextAccessor.HttpContext?.User ?? FromAuthenticationState() ?? new ClaimsPrincipal(new ClaimsIdentity());

    /// <summary>회로 처리기보다 먼저 호출된 경우의 보조 경로(이미 완료된 인증 상태만 사용, 차단 대기 없음).</summary>
    private ClaimsPrincipal? FromAuthenticationState()
    {
        var task = services.GetService<AuthenticationStateProvider>()?.GetAuthenticationStateAsync();
        return task is { IsCompletedSuccessfully: true } ? task.Result.User : null;
    }

    public string UserName => Principal.Identity?.IsAuthenticated == true ? Principal.Identity.Name ?? "unknown" : "anonymous";

    public bool IsInRole(string role) => Principal.IsInRole(role);

    public int? OwnerScopeId =>
        IsInRole(Application.Common.Roles.OwnerViewer) && int.TryParse(Principal.FindFirstValue(AppClaims.OwnerId), out var id)
            ? id
            : null;

    internal void SetCircuitUser(ClaimsPrincipal user) => _circuitUser = user;
}

public sealed class UserCircuitHandler(AuthenticationStateProvider authenticationStateProvider, ICurrentUser currentUser)
    : CircuitHandler, IDisposable
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationChanged;
        return base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override async Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        ((CurrentUser)currentUser).SetCircuitUser(state.User);
    }

    private void OnAuthenticationChanged(Task<AuthenticationState> task) =>
        _ = UpdateAsync(task);

    private async Task UpdateAsync(Task<AuthenticationState> task)
    {
        var state = await task.ConfigureAwait(false);
        ((CurrentUser)currentUser).SetCircuitUser(state.User);
    }

    public void Dispose() => authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationChanged;
}
