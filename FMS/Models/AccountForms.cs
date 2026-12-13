
using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public static class AccountValidationRules
{
    // Eight or more characters with upper/lowercase letters, a digit and a non-space symbol.
    public const string StrongPasswordPattern = @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9\s])\S{8,100}$";
    public const string StrongPasswordMessage = "Use 8–100 characters with uppercase and lowercase letters, a number, and a special character. Do not include spaces.";
}

public static class UserRoleExtensions
{
    public static string ToDisplayName(this UserRole role) => role == UserRole.Customer ? "Client" : role.ToString();
}

public sealed class RegisterViewModel
{
    [Required, StringLength(100, MinimumLength = 2)]
    [Display(Name = "Your name")]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Required, StringLength(100, MinimumLength = 8)]
    [RegularExpression(AccountValidationRules.StrongPasswordPattern, ErrorMessage = AccountValidationRules.StrongPasswordMessage)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required, Compare(nameof(Password))]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";

    [Required]
    [EnumDataType(typeof(UserRole), ErrorMessage = "Choose a valid account type.")]
    [Display(Name = "I want to")]
    public UserRole? Role { get; set; }
}

public sealed class LoginViewModel
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Required]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Display(Name = "Keep me signed in")]
    public bool RememberMe { get; set; }
}

public sealed class ForgotPasswordViewModel
{
    [Required, EmailAddress, StringLength(254)]
    [Display(Name = "Email address")]
    public string Email { get; set; } = "";
}

public sealed class ResetPasswordViewModel
{
    [Required, StringLength(2048)]
    public string Token { get; set; } = "";

    [Required, StringLength(100, MinimumLength = 8)]
    [RegularExpression(AccountValidationRules.StrongPasswordPattern, ErrorMessage = AccountValidationRules.StrongPasswordMessage)]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required, Compare(nameof(Password))]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class EditProfileViewModel
{
    [Required, StringLength(100, MinimumLength = 2)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = "";

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Phone, StringLength(32)]
    [Display(Name = "Phone number")]
    public string? PhoneNumber { get; set; }

    [Display(Name = "Profile photo")]
    public IFormFile? ProfilePhoto { get; set; }

    public string? ProfilePicture { get; set; }
    public UserRole Role { get; set; }
}

public sealed class AdminDashboardViewModel
{
    public string? Search { get; set; }
    public string? RoleFilter { get; set; }
    public int TotalAccounts { get; set; }
    public int CustomerCount { get; set; }
    public int FreelancerCount { get; set; }
    public int AdminCount { get; set; }
    public IReadOnlyList<User> Accounts { get; set; } = [];
}

public sealed class CustomerProfileFormModel
{
    [StringLength(200)]
    [Display(Name = "Company name")]
    public string? CompanyName { get; set; }

    [StringLength(1000)]
    [Display(Name = "Billing address")]
    public string? BillingAddress { get; set; }

    [StringLength(100)]
    [Display(Name = "Country")]
    public string? Country { get; set; }
}

public sealed class ProfileManagementViewModel
{
    public EditProfileViewModel PersonalInfo { get; set; } = new();

    public FreelancerMatchingForm ProfessionalInfo { get; set; } = new();

    public CustomerProfileFormModel CustomerInfo { get; set; } = new();
}
