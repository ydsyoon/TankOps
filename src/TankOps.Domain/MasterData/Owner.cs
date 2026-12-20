using TankOps.Domain.Common;

namespace TankOps.Domain.MasterData;

/// <summary>화주: 탱크를 임차해 제품을 보관하는 회사. 재고 소유권의 단위.</summary>
public sealed class Owner
{
    public int Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string BizRegNo { get; private set; } = null!;
    public bool IsActive { get; private set; }

    private Owner() { }

    public static Owner Create(string code, string name, string bizRegNo)
    {
        var normalized = Guard.NotBlank(bizRegNo, "사업자등록번호", 12).Replace("-", "", StringComparison.Ordinal);
        if (normalized.Length != 10 || !normalized.All(char.IsAsciiDigit))
        {
            throw new DomainException("VALIDATION", "사업자등록번호는 숫자 10자리여야 합니다.");
        }

        return new Owner
        {
            Code = Guard.NotBlank(code, "화주 코드", 20).ToUpperInvariant(),
            Name = Guard.NotBlank(name, "화주명", 100),
            BizRegNo = normalized,
            IsActive = true,
        };
    }

    public void Rename(string name) => Name = Guard.NotBlank(name, "화주명", 100);

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
