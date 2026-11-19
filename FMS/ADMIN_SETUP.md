# Admin setup

Admin accounts are created from server configuration. They cannot be selected in public registration, and the admin dashboard cannot promote another account to Admin.

## Local development

From the repository root, initialize .NET user secrets once and set the admin identity:

```powershell
dotnet user-secrets init --project FMS/FMS.csproj
dotnet user-secrets set "FMS_ADMIN_EMAIL" "admin@example.com" --project FMS/FMS.csproj
dotnet user-secrets set "FMS_ADMIN_NAME" "Marketplace Admin" --project FMS/FMS.csproj
dotnet user-secrets set "FMS_ADMIN_PASSWORD" "use-a-unique-password-of-at-least-12-characters" --project FMS/FMS.csproj
```

Start the app in the Development environment. On startup, it creates the admin account if that email is not already registered. Use the same email on later starts; the app does not reset an existing admin password from configuration.

If the configured email already belongs to a Customer or Freelancer account, startup stops with an error. Choose a different email rather than granting admin access to a public account.

## Admin dashboard

Sign in at `/Account/Login`. Admins are redirected to `/Admin`, where they can search and filter accounts and change Customer/Freelancer roles. Admin accounts are read-only in this dashboard. Role changes are checked against the database on each authenticated request, so the affected user's old session is rejected on their next request.

The **Payment verification** page lists pending project payments. This app does not process card, bank, or e-wallet transactions; customers must complete payment through the agreed external channel and submit its transaction reference. Verify the reference against the actual received funds before marking a payment successful. Successful verification unlocks the related work approval and notifies the customer and freelancer.

## Deployment

Set `FMS_ADMIN_EMAIL`, `FMS_ADMIN_NAME`, and `FMS_ADMIN_PASSWORD` as protected deployment environment variables. Do not commit credentials to `appsettings.json`, launch settings, or source control. Use a unique password with at least 12 characters.
