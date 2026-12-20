using System.Reflection;
using System.Text.RegularExpressions;

namespace TankOps.Architecture.Tests;

/// <summary>설계서 §3.2 계층 규칙을 어셈블리 참조로 검사한다(ADR-0001).</summary>
public class LayerRulesTests
{
    private static readonly Assembly Domain = typeof(Domain.Orders.Order).Assembly;
    private static readonly Assembly Application = typeof(Application.Orders.OrderService).Assembly;
    private static readonly Assembly Infrastructure = typeof(Infrastructure.Persistence.TankOpsDbContext).Assembly;

    private static string[] References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

    [Fact]
    public void Domain은_다른_프로젝트와_외부_패키지를_참조하지_않는다()
    {
        var refs = References(Domain);

        refs.ShouldAllBe(r => r == "System.Runtime" || r.StartsWith("System.", StringComparison.Ordinal) || r == "netstandard");
    }

    [Fact]
    public void Application은_Domain만_참조하고_Infrastructure와_Web을_모른다()
    {
        var refs = References(Application);

        refs.ShouldContain("TankOps.Domain");
        refs.ShouldNotContain("TankOps.Infrastructure");
        refs.ShouldNotContain("TankOps.Web");
        refs.ShouldNotContain(r => r.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal));
        refs.ShouldNotContain(r => r.StartsWith("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure는_Web과_Worker를_참조하지_않는다()
    {
        var refs = References(Infrastructure);

        refs.ShouldNotContain("TankOps.Web");
        refs.ShouldNotContain("TankOps.Worker");
    }

    [Fact]
    public void Domain의_수량_속성은_float_double을_쓰지_않는다()
    {
        // NFR-01: 수량·금액에 부동소수점 금지(VCF 계산 내부는 P2 에서 VcfCalculator 한 곳만 예외).
        var offenders = Domain.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(p => p.PropertyType == typeof(double) || p.PropertyType == typeof(float) ||
                            p.PropertyType == typeof(double?) || p.PropertyType == typeof(float?))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();

        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void 업무규칙_예외코드는_카탈로그에_있는_ID만_쓴다()
    {
        // 소스의 DomainException("BR-xx", ...) 코드가 docs/business-rules.md 에 정의되어 있는지 확인.
        var root = FindRepoRoot();
        var catalog = File.ReadAllText(Path.Combine(root, "docs", "business-rules.md"));
        var defined = Regex.Matches(catalog, @"^\| (BR-\d{2}b?) \|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToHashSet();

        var used = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "DomainException\\(\\s*\"(BR-\\d{2}b?)\"").Select(m => m.Groups[1].Value))
            .ToHashSet();

        used.ShouldNotBeEmpty();
        used.Except(defined).ShouldBeEmpty();
    }

    internal static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TankOps.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("저장소 루트(TankOps.slnx)를 찾을 수 없습니다.");
    }
}
