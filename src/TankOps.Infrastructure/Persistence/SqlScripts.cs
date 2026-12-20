using System.Reflection;

namespace TankOps.Infrastructure.Persistence;

/// <summary>db/ 폴더의 SQL 스크립트(임베디드 리소스)를 읽는다. 마이그레이션에서 사용.</summary>
public static class SqlScripts
{
    public static string Read(string relativePath)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var wanted = Normalize("db/" + relativePath);

        // 리소스 이름의 경로 구분자는 빌드한 OS 에 따라 '\' 또는 '/' 이다.
        var name = assembly.GetManifestResourceNames().SingleOrDefault(n => Normalize(n) == wanted)
            ?? throw new InvalidOperationException($"SQL 스크립트 리소스를 찾을 수 없습니다: {wanted}");

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}
