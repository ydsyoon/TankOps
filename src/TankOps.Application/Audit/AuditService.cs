using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;

namespace TankOps.Application.Audit;

public sealed record AuditLogDto(long Id, DateTimeOffset At, string UserName, string EntityType, string EntityKey, string Action, string Changes);

/// <summary>감사 로그 조회(FR-71). 기록은 Infrastructure 의 SaveChanges 인터셉터가 한다.</summary>
public sealed class AuditService(IAppDbContext db, ICurrentUser user)
{
    public async Task<IReadOnlyList<AuditLogDto>> SearchAsync(DateOnly from, DateOnly to, string? entityType, string? userName, CancellationToken ct = default)
    {
        user.EnsureRole("감사 로그를 볼 권한이 없습니다.", Roles.Admin, Roles.Supervisor);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(9));
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(9));
        var query = db.AuditLogs.AsNoTracking().Where(a => a.At >= start && a.At < end);
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            query = query.Where(a => a.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(userName))
        {
            query = query.Where(a => a.UserName == userName);
        }

        return await query.OrderByDescending(a => a.Id).Take(1_000)
            .Select(a => new AuditLogDto(a.Id, a.At, a.UserName, a.EntityType, a.EntityKey, a.Action, a.Changes))
            .ToListAsync(ct).ConfigureAwait(false);
    }
}
