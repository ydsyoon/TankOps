using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TankOps.Application.Common;
using TankOps.Domain.Common;

namespace TankOps.Web.Endpoints;

/// <summary>업무 예외 → RFC 9457 Problem Details. 업무 규칙 위반은 422 + 규칙 ID(code).</summary>
public sealed class ProblemExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!httpContext.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
        {
            return false;
        }

        (int status, string title, string? code) = exception switch
        {
            DomainException d => (StatusCodes.Status422UnprocessableEntity, "업무 규칙 위반", d.Code),
            NotFoundException => (StatusCodes.Status404NotFound, "대상 없음", null),
            ForbiddenException => (StatusCodes.Status403Forbidden, "권한 없음", null),
            ConcurrencyConflictException => (StatusCodes.Status409Conflict, "동시성 충돌", "BR-01b"),
            _ => (0, string.Empty, null),
        };

        if (status == 0)
        {
            return false;
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = exception.Message };
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        }).ConfigureAwait(false);
    }
}
