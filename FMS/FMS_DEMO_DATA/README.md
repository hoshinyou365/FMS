# FMS sample database data pack

## Populate every application table

After running FMS once in Development, open PowerShell in the project folder and run:

```powershell
.\FMS_DEMO_DATA\Add-FMS-DemoRecords.ps1
```

The importer targets LocalDB's `FMS_DB` by default and uses Windows authentication with `sqlcmd`.
Pass `-Server` or `-Database` if your local configuration differs. Add `-Preview` to see
the resulting counts in a transaction that rolls back.

The importer preserves existing rows and checks that all application tables have at
least 30 records. Some totals are higher because the import includes complete
linked examples, including downloadable sample attachments, accepted service
orders, contracts, synthetic payments, progress, reviews, and enquiries. Run
this in a local demo database. The import is repeatable.

## Original sample pack

This data pack was generated against the latest FMS model in this project (`FMS/Models/DB.cs` and `FMS/Models/Migrations/DBModelSnapshot.cs`). It uses actual FMS tables and columns. It does **not** invent Event, Venue, IndexBanner or Registration tables because those do not exist in FMS.

## What's included

- 20 demo freelancer accounts and 20 demo customer accounts
- Freelancer and customer profiles
- 20 service categories, 20 skills and 20 tags
- 20 services, with Basic / Standard / Premium packages (60 packages)
- 20 portfolio showcase entries and skill/tag links
- 20 normal public job requests with 20 pending proposals
- 5 additional specific-service order requests with 5 pending `ServiceOrderInvitations`
- Sample messages and notifications
- Tab-separated `.txt` source files in `Data/`, similar to the sample data pack supplied

The five specific-service requests are intentionally separate from the normal job requests. They create pending invitations for the selected service freelancer and are not normal open applications.

## How to copy the sample records into your own database

1. Extract the FMS ZIP.
2. Open `FMS.slnx` and run the application once in the **Development** launch profile. This lets EF Core apply the migrations and create/update the schema.
3. Open SQL Server Management Studio (SSMS) or Visual Studio SQL Server Object Explorer.
4. Connect to the same LocalDB/SQL Server instance used by the FMS connection string.
5. Select the FMS database (normally `FMS_DB`).
6. Open `FMS_Demo_Data.sql`, copy all SQL, paste it into a new query window connected to that database, and execute it.
7. Refresh the tables in Object Explorer.

The SQL script is transactional and idempotent: it inserts missing sample rows only, does not delete existing user data, does not overwrite existing account credentials, and can be run more than once. If the Development seeder already created matching demo rows, the script reuses those accounts and adds any missing showcase records. It does not fabricate contracts, accepted payments, payment receipts, payout records, reviews, private file binaries or project submissions.

## Demo login accounts

Password for newly inserted demo accounts: `Demo@12345`

Freelancers: `demo.freelancer01@fms.local` through `demo.freelancer20@fms.local`

Customers: `demo.client01@fms.local` through `demo.client20@fms.local`

The password is stored using an ASP.NET Core Identity V3-compatible password hash in SQL. Existing accounts are never reset by this import.

## Data files

The `Data/` folder contains tab-delimited UTF-8 text files with headers. The files use email addresses and titles as natural references rather than fixed numeric identity values, because SQL Server generates the actual primary keys in each person's database. The SQL import script resolves those relationships automatically.

## Important notes

- Use this dataset only for local demos, coursework and testing. Do not publish the demo accounts/password on a public production deployment.
- Do not import into production or a database containing real customer data without making a backup first.
- Portfolio URLs use `example.com`, and no private file rows are fabricated. Users can upload actual files using the FMS upload forms.
- The imported direct-service invitations are pending. To test their Accept/Decline UI, sign in as the matching freelancer account and open the notifications/job request.
- If your project uses a database name other than `FMS_DB`, select the correct database in SSMS before executing the SQL. The script intentionally does not issue `USE [FMS_DB]`.
