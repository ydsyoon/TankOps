namespace TankOps.Application.Common;

/// <summary>설계서 §1.3 역할.</summary>
public static class Roles
{
    public const string Admin = nameof(Admin);
    public const string Operator = nameof(Operator);
    public const string WeighClerk = nameof(WeighClerk);
    public const string Supervisor = nameof(Supervisor);
    public const string Accountant = nameof(Accountant);
    public const string OwnerViewer = nameof(OwnerViewer);

    public static readonly IReadOnlyList<string> All = [Admin, Operator, WeighClerk, Supervisor, Accountant, OwnerViewer];
}
