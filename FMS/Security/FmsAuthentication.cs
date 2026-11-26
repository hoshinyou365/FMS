using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace FMS.Security;

public static class FmsAuthentication
{
    public const string VersionClaim = "fms:authorization-version";

    public static void ConfigureCookie(CookieAuthenticationOptions options, bool development)
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.Name = "FMS.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = ValidatePrincipalAsync;
    }

    public static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        User? user = null;
        if (int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<DB>();
            user = await db.Users.AsNoTracking().SingleOrDefaultAsync(account => account.Id == id, context.HttpContext.RequestAborted);
        }

        if (user is null || user.AccountStatus != AccountStatus.Active || !Enum.IsDefined(user.Role)
            || principal?.FindFirstValue(ClaimTypes.Role) != user.Role.ToString()
            || principal.FindFirstValue(VersionClaim) != user.AuthorizationVersion.ToString(CultureInfo.InvariantCulture))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}
