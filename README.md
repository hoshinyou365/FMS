# FMS – Freelancer Marketplace System

**Software Project / Installation Guide**  
**Version:** 1.0  
**Platform:** ASP.NET Core MVC | .NET 10 | SQL Server

FMS (Freelancer Marketplace System) is a web-based platform that connects customers with freelancers. Customers can publish job requests, discover services and freelancers, communicate with freelancers, manage project contracts and make project payments. Freelancers can create professional profiles, publish services and portfolios, submit proposals, and manage their project workspaces.

> Replace the bracketed project details in Section 1 before submitting this README. The configuration examples below are templates; use your own database, API credentials and test accounts.

---

## 1. Project information

| Item | Details |
|---|---|
| Project name | Freelancer Marketplace System (FMS) |
| Developer |Ho Shin You 25SMD07808, Ivy Fung Shu Ying 25SMD04075, Kelvin Chu Sheng Hao 25SMD11978 |
| Institution | Diploma In Information Technology |
| GitHub repository | [Repository URL, if applicable] |
| Live website | [Deployed website URL, if available] |
| Project version | 1.0 |

## 2. System requirements

| Software / component | Requirement |
|---|---|
| Operating system | Windows 10 or Windows 11 (recommended for local setup) |
| .NET SDK | .NET 10 SDK |
| Framework | ASP.NET Core MVC – `net10.0` |
| Database | Microsoft SQL Server; SQL Server LocalDB can be used for local development |
| IDE / code editor | Visual Studio 2022 with the required .NET 10 support, or Visual Studio Code |
| Web browser | Google Chrome, Microsoft Edge or Mozilla Firefox |
| Internet connection | Required for package restore and optional external services such as PayPal and AI features |
| Git | Optional; required only when cloning the repository using Git |

The project uses Entity Framework Core 10 with the SQL Server provider. NuGet dependencies are declared in `FMS.csproj` and are restored with `dotnet restore`.

## 3. Main system modules and functions

### Customer
- Register, log in and manage account/profile information.
- Browse freelancer profiles, skills, portfolios and service listings.
- Create and manage job requests with project requirements, category, budget and expected delivery time.
- Receive freelancer recommendations and review proposals or invitations.
- Communicate and manage project contracts and workspace progress.
- Make project payments and review completed work.
- Submit ratings and reviews.

### Freelancer
- Create and update a freelancer profile, skills, portfolio and service listings.
- Publish services with package options, pricing and delivery information.
- Browse available job requests and submit proposals.
- Receive job or service invitations and manage customer enquiries.
- Manage accepted contracts, project progress and final submissions.
- View wallet and payout information.
- Receive notifications and respond to customer reviews.

### Administrator / Super Administrator
- Manage user accounts and platform administration.
- Review and manage enquiries and reported content where supported.
- Manage platform operations and payment verification / payout decisions.
- Access privileged account-management functions according to the assigned role.

### Additional system functions
- Freelancer recommendation and matching based on project and profile information. Optional OpenAI embedding-based semantic matching can be enabled; deterministic matching remains available when semantic matching is disabled or unavailable.
- AI-assisted profile introduction and marketing-content generation through the Gemini API.
- Project contract, milestone / progress tracking and notifications.
- PayPal integration configured for Sandbox or Live mode, and DuitNow QR payment evidence with administrator verification.
- Review and rating management.

## 4. Project package / folder structure

The submitted ZIP contains the `FMS` ASP.NET Core MVC project. Important folders and files include:

```text
FMS/
├── Controllers/             MVC controllers for system modules
├── Models/                  Entity models, view models and database context
│   └── Migrations/          Entity Framework Core database migrations
├── Views/                   Razor views for the MVC pages
├── Services/                Business logic, payment, email, AI and other services
├── Security/                Authentication and authorization helpers
├── wwwroot/                 CSS, JavaScript and uploaded/static web assets
├── App_Data/                Application data files, including DuitNow QR asset
├── FMS_DEMO_DATA/           Optional demo-data scripts and supporting files
├── Properties/              Local launch settings
├── appsettings.json         Default application configuration
├── appsettings.Development.json
├── Program.cs               Application startup and service configuration
├── FMS.csproj               Project and NuGet package definitions
└── README.md                Project installation guide
```

Do not publish real user information, private uploads, database passwords, API keys or payment credentials in the source repository.

## 5. Download and prepare the application

1. Install the .NET 10 SDK. Confirm the installation by opening Command Prompt or PowerShell and running:

   ```powershell
   dotnet --version
   ```

   The returned SDK version should be `10.x`.

2. Install Microsoft SQL Server LocalDB for local development, or prepare an accessible SQL Server instance. If using Visual Studio, ensure the required ASP.NET and .NET development components are installed.

3. Extract the submitted ZIP file, or clone/download the project repository.

4. Open the extracted project folder and locate:

   ```text
   FMS/FMS.csproj
   ```

5. Open the `FMS` folder in Visual Studio or use a terminal and change the current directory to the folder containing `FMS.csproj`.

## 6. Database configuration and installation

### Step 1 – Configure the database connection

The supplied `appsettings.json` uses the following LocalDB connection string for local development:

```json
{
  "ConnectionStrings": {
    "FMS": "Server=(LocalDB)\\MSSQLLocalDB;Database=FMS_DB;Trusted_Connection=True;TrustServerCertificate=True"
  }
}
```

This is a local development example. If you use another SQL Server instance, replace the `ConnectionStrings:FMS` value with the connection string provided for that database. Do not use a production database password in a committed JSON file. For deployment, configure the connection string using the hosting provider's environment-variable / application-settings facility, for example `ConnectionStrings__FMS`.

### Step 2 – Restore project dependencies

Open a terminal in the directory containing `FMS.csproj` and run:

```powershell
dotnet restore
```

### Step 3 – Create / update the database

The application is configured to apply Entity Framework Core migrations automatically during startup by calling `Database.MigrateAsync()`. When the application starts successfully and the configured SQL Server database is reachable, the migration process creates or updates the database schema.

The project includes its migration files under `Models/Migrations/`. You normally do not need to manually create each table or import a database SQL file for a fresh local installation.

> Important: Back up an existing database before deploying new migrations. Do not point a test installation at a database containing important data unless you have permission and a backup.

### Step 4 – Run the application

Run the following command from the folder containing `FMS.csproj`:

```powershell
dotnet run
```

The included Development launch profile uses these local addresses:

- HTTP: `http://localhost:5218`
- HTTPS: `https://localhost:7184`

Open the URL shown in the terminal if it differs. Keep the application process running while using the website.

## 7. Initial administrator account configuration

The application can provision an Administrator and a Super Administrator account at startup using environment variables. Configure the required values before the first run if these accounts are needed.

**Administrator**

```powershell
$env:FMS_ADMIN_EMAIL = "admin@gmail.com"
$env:FMS_ADMIN_NAME = "FMS Administrator"
$env:FMS_ADMIN_PASSWORD = "Admin123!"
```

**Super Administrator**

```powershell
$env:FMS_SUPERADMIN_EMAIL = "superadmin@gmail.com"
$env:FMS_SUPERADMIN_NAME = "FMS Super Administrator"
$env:FMS_SUPERADMIN_PASSWORD = "Superadmin123!"
```

Use different email addresses for the two privileged accounts. The password must be 12–128 characters. These are examples only: replace them with secure values and never commit actual credentials to GitHub. Provisioning creates an account only if the configured email does not already exist; it does not promote an existing account to a privileged role.

## 8. Optional integrations and configuration

The core website and database can run without enabling every external integration. The following features require their own valid service configuration.

### 8.1 Gemini AI features

Gemini is used for AI-assisted freelancer profile introductions and marketing-content generation. Configure the API key using a secure environment variable or .NET user secrets:

```terminal
dotnet user-secrets set "Gemini:ApiKey" "AQ.Ab8RN6LSJxBDXjJ9SISdv-dBva28q-x_wlZKY8DJ9dWbe3-jJQ" --project ".\FMS\FMS.csproj"
```

If the key is missing or invalid, the related AI generation functions may be unavailable. Users can still enter profile or marketing content manually.

### 8.2 OpenAI semantic freelancer matching (optional)

The recommendation module supports optional semantic matching using OpenAI embeddings. The default configuration has semantic matching disabled. To enable it, configure:

```powershell
$env:Recommendations__EnableSemanticMatching = "true"
$env:Recommendations__ApiKey = "AQ.Ab8RN6LSJxBDXjJ9SISdv-dBva28q-x_wlZKY8DJ9dWbe3-jJQ"
$env:Recommendations__EmbeddingModel = "text-embedding-3-small"
```

The recommendation service can fall back to deterministic matching if semantic matching is disabled or unavailable. Keep API keys private and monitor external API usage.

### 8.3 PayPal payment integration

The supplied configuration defaults to PayPal Sandbox and Malaysian Ringgit (`MYR`). Configure the following values using environment variables or secure application settings:

```terminal
dotnet user-secrets set "PayPal:Mode" "Sandbox" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PayPal:ClientId" "AQJ0jK_IDm6LNiIpEKd2Qx8p4-JM60ylJ0bvXFfYuXAd7RGPaZEyj6g9N4lA0htkol5vcxpOZk7tL9sX" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PayPal:ClientSecret" "EDXrte1A0D6rYCEAhLDVa_rg3q98lzXXfJLLRH-nCr1Eb_guAQE4bVEJQD6zXhmIusvARMbbfdy-aNJf" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PayPal:Currency" "MYR" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PayPal:PlatformCommissionPercent" "8" --project ".\FMS\FMS.csproj"
```

customer paypal acc
- sb-8fak154152707@personal.example.com
- Fx8&+bHb
freelancer
- sb-zhwu354320145@personal.example.com

Use `Sandbox` for testing. Live payments require valid Live credentials and the correct PayPal configuration. Do not put real payment credentials in source control. The application also supports DuitNow QR payment evidence and administrator verification; confirm that the supplied QR asset is present under `App_Data/DuitNowQr/`.

### 8.4 Password-reset email (optional)

Password-reset email delivery requires SMTP settings and a public application URL. Configure these settings using the corresponding environment variables:

```terminal
dotnet user-secrets set "PasswordResetEmail:SmtpHost" "smtp.gmail.com" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:SmtpPort" "587" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:SmtpUserName" "fms.support07@gmail.com" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:SmtpPassword" "nalz mreo lfux aaf" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:EnableSsl" "true" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:FromAddress" "fms.support07@gmail.com" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:FromName" "FMS Support" --project ".\FMS\FMS.csproj"
dotnet user-secrets set "PasswordResetEmail:PublicBaseUrl" "https://localhost:7184" --project ".\FMS\FMS.csproj"
```

Use credentials supplied by your email provider. If SMTP is not configured, password-reset email delivery will not work. Never publish SMTP credentials.

## 9. Login and demonstration accounts

When the application runs in the `Development` environment, the `DemoDataSeeder` creates sample customer and freelancer accounts and related demonstration records if the demo marker account does not already exist.

| Role | Demo email | Password |
|---|---|---|
| Freelancer | `hoshinyou365@gmail.com` | `Shin_2007` |
| Customer | `ivan@gmail.com` | `Shin_2007` |
| Superadmin | `superadmin@gmail.com` | `Superadmin123!` |

The seeder creates additional numbered demo accounts (`01` to `20`) for both roles. For example, `demo.freelancer02@fms.local` and `demo.client02@fms.local` use the same demo password in a local Development database.

These are disposable local demonstration accounts only. Do not use them on a public production website. The sample seeder does not create Administrator or Super Administrator accounts; configure those separately using Section 7.

## 10. Demonstration and system testing

Use the following procedure to demonstrate the main system workflow:

1. Start the application and log in with a local demo Customer account.
2. Browse the freelancer directory and available service listings.
3. Create a job request with a title, description, category, budget, required skills and expected delivery period.
4. Review the recommended freelancers, then inspect a freelancer profile or service.
5. Log out and log in with a demo Freelancer account.
6. Browse open job requests and submit a proposal, or review a service invitation where available.
7. Return to the Customer account and review proposals / invitations.
8. Continue with the contract workflow when the required parties have accepted the project terms.
9. Test project progress updates, messages, notifications and final submission / review functions.
10. Test payment functions only with the configured PayPal Sandbox or the intended demonstration DuitNow process. Do not use real payment credentials for a classroom demonstration.
11. Log out and confirm that protected pages require the appropriate authenticated role.

Also verify that customer, freelancer, Administrator and Super Administrator pages are restricted according to their permissions.

## 11. Common problems and solutions

| Problem | Possible solution |
|---|---|
| `dotnet` command is not recognized | Install the .NET 10 SDK and reopen the terminal. Check `dotnet --version`. |
| NuGet restore fails | Check the internet connection and run `dotnet restore` again. |
| Database connection fails | Confirm SQL Server / LocalDB is installed and running, and check `ConnectionStrings:FMS`. |
| Database migration fails | Check the database connection and permissions. Review the application output for the migration error. Back up an existing database before retrying changes. |
| Website does not open | Use the localhost URL printed by `dotnet run`; confirm the application is still running and the port is not occupied. |
| Login fails | Check the email and password, confirm the account exists in the selected database, and ensure the account is active. |
| Demo accounts are missing | Confirm the application is running with `ASPNETCORE_ENVIRONMENT=Development`. The demo seeder is not run in other environments. |
| Gemini feature is unavailable | Check `Gemini__ApiKey`, API access and application logs. The key must be configured on the server, not only on the local computer. |
| Semantic matching is unavailable | Confirm `Recommendations__EnableSemanticMatching` is `true` and `Recommendations__ApiKey` is configured. Deterministic matching can still be used. |
| PayPal payment cannot proceed | Confirm Sandbox / Live mode matches the credentials, and check the Client ID, Client Secret, currency and PayPal account configuration. |
| Password-reset email is not received | Check SMTP host, port, username, password, sender address, SSL setting and public base URL. Check spam and provider restrictions. |
| Uploaded files cannot be opened | Confirm the application has permission to access its upload / private-file storage and that the required files exist. |

## 12. Stop, restart and reset the application

- To stop the local application, press `Ctrl + C` in the terminal running `dotnet run`.
- To restart it, run `dotnet run` again from the directory containing `FMS.csproj`.
- The database records remain in SQL Server after the application is stopped.
- Back up the database before clearing or resetting any records. Recreating the database removes its existing users, jobs, services, contracts, payment records and other stored information.
- Do not delete application upload folders if you need to retain user profile images, service images or project attachments.

## 13. Online deployment and security notes

For online access, publish the ASP.NET Core application to a compatible .NET 10 hosting environment and configure a reachable SQL Server database. The hosting environment must provide the correct runtime, database connectivity, persistent storage where required, HTTPS and the application settings described above.

Before deployment:

- Set the production database connection string securely.
- Configure privileged accounts with strong unique passwords.
- Use HTTPS and secure production authentication settings.
- Configure external API, SMTP and PayPal credentials through protected hosting settings.
- Do not deploy with Development mode or public demo accounts enabled.
- Protect private uploads and DuitNow / payment evidence from public access.
- Back up the database and confirm that the hosting environment supports required file storage.
- Test database migrations and the main customer / freelancer workflows in a staging environment first.

## 14. Submission checklist and support

Before submitting the project, confirm that the package includes:

- Complete `FMS` source code and project files.
- `FMS.csproj` and all required NuGet package references.
- Entity Framework Core migration files under `Models/Migrations/`.
- Required static assets and the DuitNow QR asset, if the payment demonstration uses it.
- `FMS_DEMO_DATA/` files if they are part of the required demonstration / submission package.
- This `README.md` installation guide.
- Working demonstration account instructions and a lecturer-accessible URL, if deployed.

Test the installation on another computer or a clean environment using only the submitted files. Record the actual test date, Windows version, .NET SDK version, database version and test result before final submission.

**Known configuration note:** AI generation, OpenAI semantic matching, PayPal transactions and password-reset email depend on valid external-service configuration. Their availability is separate from the basic application and database startup.
