# Customer enquiry management

Open **My enquiries** from the customer dashboard or **Customer enquiries** from the admin dashboard. The module is available at `/Enquiries` and uses the existing FMS sign-in and theme.

- Customers can submit, search, filter, and track their own enquiries; edit or delete open enquiries before the first reply; reply, close, and reopen conversations.
- Admins can search all customer enquiries, reply, and set their status to Open, In progress, Resolved, or Closed.
- A staff reply moves an open enquiry to In progress. A customer follow-up reopens a resolved enquiry. Closed conversations must be reopened before replying.
- Deletion has a dedicated confirmation page. Enquiries with replies retain their conversation history and can be closed instead.
- Every mutation uses an anti-forgery token and returns success or error feedback. Validation and database write failures preserve entered text. SQL Server row versions reject stale edits, replies, status changes, and deletions.
- Lists use ten records per page, ordered by recent activity. Dates display explicitly in UTC.

## Database

The `CustomerEnquiryManagement` EF Core migration adds `CustomerEnquiries` and `EnquiryReplies`, indexes, foreign keys, enum constraints, and optimistic concurrency. The application already applies pending migrations in `Program.cs` when it starts. No manual SQL changes are needed.

## Verification

From the repository root on Windows with .NET 10 and SQL Server LocalDB installed:

```powershell
dotnet build FMS/FMS.csproj
dotnet run --project tests/FMS.Enquiries.Checks/FMS.Enquiries.Checks.csproj
```

The check runner starts an isolated HTTP server with test-only header authentication and a uniquely named LocalDB database stored under its ignored `obj` folder. It applies and rolls back migrations and checks authorization, ownership, validation, enquiry actions, replies, stale submissions, HTML escaping, search, pagination, anti-forgery failures, and simulated database failures. It removes its own test database at the end and never opens `FMS_DB`.
