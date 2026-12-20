using Microsoft.AspNetCore.Components;
using MudBlazor;
using TankOps.Application.Common;
using TankOps.Domain.Common;

namespace TankOps.Web.Components.Common;

/// <summary>화면 공통: 업무 예외를 스낵바로 보여주고(규칙 ID 포함), 처리 중 표시를 관리한다.</summary>
public abstract class AppComponentBase : ComponentBase
{
    [Inject]
    protected ISnackbar Snackbar { get; set; } = default!;

    protected bool Busy { get; private set; }

    protected async Task<bool> RunAsync(Func<Task> action, string? success = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        Busy = true;
        try
        {
            await action();
            if (success is not null)
            {
                Snackbar.Add(success, Severity.Success);
            }

            return true;
        }
        catch (DomainException ex)
        {
            Snackbar.Add($"[{ex.Code}] {ex.Message}", Severity.Warning);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException or ConcurrencyConflictException)
        {
            Snackbar.Add(ex.Message, Severity.Error);
        }
        finally
        {
            Busy = false;
        }

        return false;
    }

    protected static string N0(decimal value) => value.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ko-KR"));
}
