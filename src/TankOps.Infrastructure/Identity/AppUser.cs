using Microsoft.AspNetCore.Identity;

namespace TankOps.Infrastructure.Identity;

public sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>OwnerViewer 역할 사용자의 소속 화주.</summary>
    public int? OwnerId { get; set; }
}
