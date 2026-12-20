namespace TankOps.Domain.Common;

internal static class Guard
{
    public static string NotBlank(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException("VALIDATION", $"{field}은(는) 필수입니다.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException("VALIDATION", $"{field}은(는) {maxLength}자 이하여야 합니다.");
        }

        return trimmed;
    }

    public static decimal Positive(decimal value, string field)
    {
        if (value <= 0)
        {
            throw new DomainException("VALIDATION", $"{field}은(는) 0보다 커야 합니다.");
        }

        return value;
    }
}

/// <summary>Application 에서 쓰는 공개 입력 검사(도메인 Guard 는 internal).</summary>
public static class Guard2
{
    public static string NotBlank(string? value, string field, int maxLength = 200) => Guard.NotBlank(value, field, maxLength);
}
