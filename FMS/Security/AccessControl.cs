using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace FMS.Security;

public static class AccessControl
{
    public const string AdministratorRoles = nameof(UserRole.Admin) + "," + nameof(UserRole.SuperAdmin);
    public const string SupportRoles = nameof(UserRole.Customer) + "," + AdministratorRoles;
    public const string ReviewRoles = nameof(UserRole.Customer) + "," + nameof(UserRole.Freelancer) + "," + AdministratorRoles;
    public const string Administrators = "Administrators";
    public const string SuperAdmins = "SuperAdmins";

    public static bool IsAdministrator(this ClaimsPrincipal principal) =>
        principal.IsInRole(nameof(UserRole.Admin)) || principal.IsSuperAdmin();

    public static bool IsSuperAdmin(this ClaimsPrincipal principal) => principal.IsInRole(nameof(UserRole.SuperAdmin));

    public static IServiceCollection AddFmsAuthorization(this IServiceCollection services) => services.AddAuthorization(options =>
    {
        options.AddPolicy(Administrators, policy => policy.RequireAuthenticatedUser().RequireRole(nameof(UserRole.Admin), nameof(UserRole.SuperAdmin)));
        options.AddPolicy(SuperAdmins, policy => policy.RequireAuthenticatedUser().RequireRole(nameof(UserRole.SuperAdmin)));
    });
}
