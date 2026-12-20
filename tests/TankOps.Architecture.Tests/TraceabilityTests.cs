using System.Text.RegularExpressions;

namespace TankOps.Architecture.Tests;

/// <summary>
/// NFR-07 업무 규칙 추적성: 소스에서 검사하는 BR 은 모두 테스트 이름(BRxx_)으로 검증되어야 한다.
/// </summary>
public class TraceabilityTests
{
    [Fact]
    public void 소스에서_검사하는_업무규칙은_모두_테스트가_있다()
    {
        var root = LayerRulesTests.FindRepoRoot();

        var enforced = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\"(BR-\\d{2}b?)\"").Select(m => m.Groups[1].Value))
            .ToHashSet();

        enforced.ShouldNotBeEmpty();

        var testText = string.Join('\n', Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText));

        var untested = enforced
            .Where(br => !Regex.IsMatch(testText, $@"\b{br.Replace("-", string.Empty, StringComparison.Ordinal)}_|_{br.Replace("-", string.Empty, StringComparison.Ordinal)}_"))
            .Order()
            .ToList();

        untested.ShouldBeEmpty($"테스트 이름에 BR ID 가 없는 규칙: {string.Join(", ", untested)}");
    }
}
