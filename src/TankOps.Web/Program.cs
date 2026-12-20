using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using Scalar.AspNetCore;
using TankOps.Application;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure;
using TankOps.Infrastructure.Identity;
using TankOps.Infrastructure.Persistence;
using TankOps.Infrastructure.Seeding;
using TankOps.Web.Components;
using TankOps.Web.Endpoints;
using TankOps.Web.Security;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddTankOpsInfrastructure();
builder.Services.AddTankOpsApplication(
    builder.Configuration.GetSection("Operations").Get<OperationsOptions>(),
    builder.Configuration.GetSection("Integration:ErpInbound").Get<TankOps.Application.Integration.ErpInboundOptions>());
builder.Services.AddTankOpsErpClient(builder.Configuration);

// 인증·권한: ASP.NET Core Identity(쿠키) + 역할(설계서 §10)
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/denied";
    options.Cookie.Name = "TankOps.Auth";
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = TimeSpan.FromHours(10);
    options.SlidingExpiration = true;

    // API 는 로그인 페이지로 돌리지 않고 401/403 을 돌려준다.
    options.Events.OnRedirectToLogin = ctx => ApiAwareRedirect(ctx, StatusCodes.Status401Unauthorized);
    options.Events.OnRedirectToAccessDenied = ctx => ApiAwareRedirect(ctx, StatusCodes.Status403Forbidden);
});
builder.Services.AddAuthorization();
builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        options.User.RequireUniqueEmail = false;
    })
    .AddTankOpsIdentityStores()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<AppClaimsFactory>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<CircuitHandler, UserCircuitHandler>();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddOpenApi();

var app = builder.Build();

await InitializeDatabaseAsync(app).ConfigureAwait(false);

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapTankOpsApi();
app.MapTankOpsOperationsApi();
// 데스크톱 계근 단말(P4)용 로그인: 같은 Identity 쿠키를 발급한다(잠금 정책 동일).
app.MapPost("/api/v1/auth/login", async (LoginRequest body, SignInManager<AppUser> signIn) =>
{
    var result = await signIn.PasswordSignInAsync(body.UserName, body.Password, isPersistent: false, lockoutOnFailure: true).ConfigureAwait(false);
    return result.Succeeded ? Results.NoContent()
        : result.IsLockedOut ? Results.Problem("계정이 잠겼습니다. 잠시 후 다시 시도하세요.", statusCode: StatusCodes.Status423Locked)
        : Results.Problem("사용자 이름 또는 비밀번호가 올바르지 않습니다.", statusCode: StatusCodes.Status401Unauthorized);
}).AllowAnonymous().DisableAntiforgery().WithTags("Auth");
app.MapGet("/api/v1/auth/me", (ICurrentUser user) =>
    Results.Ok(new { user.UserName, roles = TankOps.Application.Common.Roles.All.Where(user.IsInRole).ToArray() }))
    .RequireAuthorization().WithTags("Auth");
app.MapPost("/account/logout", async (SignInManager<AppUser> signIn) =>
{
    await signIn.SignOutAsync().ConfigureAwait(false);
    return Results.LocalRedirect("/account/login");
});
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync().ConfigureAwait(false);

static Task ApiAwareRedirect(Microsoft.AspNetCore.Authentication.RedirectContext<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions> ctx, int status)
{
    if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
    {
        ctx.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    ctx.Response.Redirect(ctx.RedirectUri);
    return Task.CompletedTask;
}

static async Task InitializeDatabaseAsync(WebApplication app)
{
    var config = app.Configuration;
    await using var scope = app.Services.CreateAsyncScope();
    if (config.GetValue("Database:MigrateOnStartup", false))
    {
        await scope.ServiceProvider.GetRequiredService<TankOpsDbContext>().Database.MigrateAsync().ConfigureAwait(false);
    }

    if (config.GetValue("Seed:Enabled", false))
    {
        await scope.ServiceProvider.GetRequiredService<DevDataSeeder>().SeedAsync().ConfigureAwait(false);
    }
}

internal sealed record LoginRequest(string UserName, string Password);
