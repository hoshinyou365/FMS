# Admin and SuperAdmin setup

Public registration accepts Client and Freelancer only. The Client role uses the existing `Customer` value (1). Freelancer = 2, Admin = 3, and SuperAdmin = 4.

## Initial provisioning

The project already has a .NET UserSecretsId. For local development, open **Manage User Secrets** for the FMS project in Visual Studio and supply the relevant keys below. For deployment, supply the same keys through protected environment variables or the deployment secret store. Never put passwords in source code, appsettings.json, launch settings, logs, or committed examples.

| Account | Required configuration keys |
| --- | --- |
| SuperAdmin | `FMS_SUPERADMIN_EMAIL`, `FMS_SUPERADMIN_NAME`, `FMS_SUPERADMIN_PASSWORD` |
| Admin (existing workflow) | `FMS_ADMIN_EMAIL`, `FMS_ADMIN_NAME`, `FMS_ADMIN_PASSWORD` |

Use a valid email (maximum 254 characters), a nonblank name (maximum 100 characters), and a unique password of 12 to 128 characters. No password values are included in this document. Each group is optional; when any key in a group is supplied, all three must be valid. Admin and SuperAdmin must use different emails.

At startup, the application migrates the database, then provisions missing accounts with the existing password hasher. Provisioning is idempotent, transactionally serialized across application instances, and validates both groups before writing either account. Existing accounts with a different role cause a clear startup error; provisioning never silently promotes an account. Existing same-role accounts retain their passwords and account status. Configuration is not a password-reset or unsuspension mechanism.

After successful initial setup, remove **all three keys** in a provisioning group if configuration should no longer provision that identity. This also avoids a startup role conflict if that account is subsequently demoted through the application. Keep at least one active SuperAdmin available; appoint a second through the dashboard before access needs to be transferred.

## Database migration

The included migration is `20261126033216_SuperAdminAccountAdministration`. It expands the Users role constraint, adds an account-status constraint and the AuthorizationVersion concurrency token, and creates AccountAudits with restrictive user foreign keys and pagination indexes. Existing users, profiles, project history, and numeric role values are preserved.

Apply with the existing startup migration workflow, or from Visual Studio Package Manager Console:

```powershell
Update-Database -Context FMS.Models.DB -Project FMS -StartupProject FMS
```

Do not generate a second migration for this feature. Rolling this migration back is allowed only before any SuperAdmin assignments, account audit records, or authorization-version changes exist. Otherwise rollback stops before modifying data; an explicit retention and session-revocation plan is required. The existing ProjectWorkspaceApplications Down migration also has a corrected named foreign-key argument so rollback uses the correct default schema.

All pre-upgrade authentication cookies are rejected once because they lack the new authorization-version claim. Users sign in again after deployment.

## Access and workflows

| Role | Account management | Administrative workflows |
| --- | --- | --- |
| Client / Freelancer | Own existing profile and marketplace workflows | No administrative access |
| Admin | Change Client/Freelancer roles with a required reason; privileged accounts are read-only | Existing project monitoring, payment verification, enquiries, review moderation, authorized file access |
| SuperAdmin | Manage all account roles, suspend/reactivate accounts, read audit history | All existing Admin workflows |

Sign in at `/Account/Login`. Admin redirects to `/Admin`; SuperAdmin redirects to `/SuperAdmin`, including from `/Account/Dashboard`.

The SuperAdmin dashboard provides role/status totals, combined search and filters, 20-account pages, and account details. Account details provide role and status changes with required reasons. `/SuperAdmin/Audit` provides read-only, searchable 20-record pages. Navigation links reuse `/Admin/Projects`, `/Admin/Payments`, `/Enquiries`, and `/Reviews/Moderation`.

### Password reset email

Forgot-password links are protected, expire after one hour, and can be used only once. Configure the following keys through User Secrets locally or protected deployment environment variables; do not commit SMTP credentials:

| Key | Purpose |
| --- | --- |
| `PasswordResetEmail__SmtpHost` | SMTP server hostname |
| `PasswordResetEmail__SmtpPort` | SMTP server port (defaults to 587) |
| `PasswordResetEmail__SmtpUserName` / `PasswordResetEmail__SmtpPassword` | Optional SMTP credentials (supply both or neither) |
| `PasswordResetEmail__EnableSsl` | Enable SMTP TLS (defaults to `true`) |
| `PasswordResetEmail__FromAddress` | Valid sender email address |
| `PasswordResetEmail__FromName` | Sender display name (defaults to `FMS`) |
| `PasswordResetEmail__PublicBaseUrl` | Public site origin, e.g. `https://fms.example.com`, with no path, query, or fragment |

Password reset is unavailable until SMTP and the public origin are configured. Successful resets increment the account authorization version, invalidating existing sign-in sessions and the reset link.
For multi-instance deployments, persist and share the ASP.NET Core Data Protection key ring between instances so a link created by one instance can be validated by another.

Administrative access does not grant Client/Freelancer identities or bypass marketplace ownership rules. Payment verification retains its existing behavior: the app does not process card, bank, or e-wallet transactions. Check the submitted reference against actual received funds before marking a payment successful.

## Account changes and audit behavior

- Administrative changes require POST, antiforgery validation, a valid enum value, the current target authorization version, and a reason of 5 to 500 trimmed characters.
- Each successful role/status change creates one audit record containing actor ID, target ID, action, previous/new role and status, reason, and UTC time. Reasons must exclude passwords, tokens, and other secrets.
- Account updates, missing marketplace profile creation, version increments, and audit inserts commit in one database transaction. Existing profiles and their historical relationships are retained.
- Every role/status writer takes the same SQL Server transaction-owned application lock, including ordinary Admin changes and startup provisioning. The actor is re-read under that lock, preventing concurrent requests from retaining permissions after a demotion.
- Self-role changes and self-suspension are rejected. The last active SuperAdmin cannot be demoted or suspended. Stale account forms return conflict feedback and require a reload.
- Suspended users cannot sign in. On every authenticated request, cookie validation checks the database role, active status, and authorization version. Role or status changes revoke old sessions even if the original role/status is later restored.
- Audit records have no edit/delete endpoints. The EF context rejects tracked audit updates/deletions, and user foreign keys prevent deleting referenced actors/targets. This is application-level protection; direct database access must remain restricted to trusted operators.

## Verification

From the repository root:

```powershell
dotnet build FMS.slnx --artifacts-path artifacts/superadmin-validation
dotnet run --project tests/FMS.Enquiries.Checks/FMS.Enquiries.Checks.csproj --artifacts-path artifacts/superadmin-validation --no-build --no-restore
```

The runner creates and deletes a uniquely named `FMS_EnquiryChecks_...` LocalDB database and starts a separate HTTP server. It does not open or migrate the application's FMS_DB. LocalDB must be able to start under the executing Windows account.

SuperAdmin checks cover all roles, inherited Admin routes, marketplace restrictions, forged registration/profile/endpoint values, antiforgery, self/last-SuperAdmin guards, role/status transitions, real cookie login and revocation, profile retention, stale forms, audit rollback, searching/pagination, concurrent demotions, provisioning, and safe migration rollback. Existing enquiry, review, and recommendation checks also run.

Verified on 26 November 2026: the isolated solution build succeeded and all **252 checks passed**, including concurrent demotions and suspensions and fault-injected audit writes for both administrative roles. The run log is `artifacts/superadmin-validation/checks.log`. Review test fixtures were updated to supply the author ID required by the existing review schema. Two existing nullable-reference warnings remain in ServicesController and ReviewChecks. Browser visual and assistive-technology checks have not been performed.
