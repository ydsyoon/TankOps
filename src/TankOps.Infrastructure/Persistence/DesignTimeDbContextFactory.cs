using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TankOps.Infrastructure.Persistence;

/// <summary>`dotnet ef migrations add` 전용. 연결 없이 모델만 만든다.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TankOpsDbContext>
{
    public TankOpsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TankOpsDbContext>()
            .UseSqlServer("Server=.;Database=TankOps;Integrated Security=true;TrustServerCertificate=true",
                sql => sql.UseCompatibilityLevel(DependencyInjection.SqlCompatibilityLevel))
            .Options;
        return new TankOpsDbContext(options);
    }
}
