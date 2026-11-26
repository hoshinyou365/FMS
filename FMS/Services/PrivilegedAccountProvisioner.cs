using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public sealed class PrivilegedAccountProvisioner(DB db, IPasswordHasher<User> passwordHasher, IConfiguration configuration)
{
    public async Task ProvisionAsync(CancellationToken token = default)
    {
        // Validate both identities before writing either one.
        var identities = new[] { Read("FMS_ADMIN", UserRole.Admin), Read("FMS_SUPERADMIN", UserRole.SuperAdmin) }
            .Where(identity => identity is not null).Cast<Identity>().ToArray();
        if (identities.Select(identity => identity.Email.ToUpperInvariant()).Distinct().Count() != identities.Length)
            throw new InvalidOperationException("Admin and SuperAdmin provisioning must use different email addresses.");
        if (identities.Length == 0) return;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AccountAdministrationService.AcquireLockAsync(db, token);
        foreach (var identity in identities)
        {
            var normalizedEmail = identity.Email.ToUpperInvariant();
            var existing = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == normalizedEmail, token);
            if (existing is not null)
            {
                if (existing.Role != identity.Role)
                    throw new InvalidOperationException($"{identity.Prefix}_EMAIL belongs to an account with a different role. Use a different email; existing accounts are never promoted by provisioning.");
                continue;
            }
            var user = new User
            {
                Email = identity.Email, NormalizedEmail = normalizedEmail, FullName = identity.Name,
                Role = identity.Role, PasswordHash = "", CreatedAtUtc = DateTime.UtcNow
            };
            user.PasswordHash = passwordHasher.HashPassword(user, identity.Password);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    private Identity? Read(string prefix, UserRole role)
    {
        var email = configuration[$"{prefix}_EMAIL"]?.Trim();
        var name = configuration[$"{prefix}_NAME"]?.Trim();
        var password = configuration[$"{prefix}_PASSWORD"];
        if (email is null && name is null && password is null) return null;
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254
            || !System.Net.Mail.MailAddress.TryCreate(email, out var address) || address.Address != email
            || string.IsNullOrWhiteSpace(name) || name.Length > 100
            || string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 128)
            throw new InvalidOperationException($"Configure {prefix}_EMAIL, {prefix}_NAME (up to 100 characters), and {prefix}_PASSWORD (12 to 128 characters) to provision {role}.");
        return new(prefix, email, name, password, role);
    }

    private sealed record Identity(string Prefix, string Email, string Name, string Password, UserRole Role);
}
