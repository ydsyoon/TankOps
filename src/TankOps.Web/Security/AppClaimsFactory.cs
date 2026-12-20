using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using TankOps.Infrastructure.Identity;

namespace TankOps.Web.Security;

/// <summary>로그인 시 표시 이름과 소속 화주(OwnerViewer 데이터 범위)를 클레임으로 넣는다.</summary>
public sealed class AppClaimsFactory(UserManager<AppUser> userManager, RoleManager<IdentityRole> roleManager, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        identity.AddClaim(new Claim(AppClaims.DisplayName, user.DisplayName));
        if (user.OwnerId is { } ownerId)
        {
            identity.AddClaim(new Claim(AppClaims.OwnerId, ownerId.ToString(CultureInfo.InvariantCulture)));
        }

        return identity;
    }
}
