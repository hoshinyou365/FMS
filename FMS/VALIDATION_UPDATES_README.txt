FMS VALIDATION UPDATES

1. Registration validation
- Server-side checks for name, email, account role, password and confirmation.
- Field-level validation messages are displayed on the registration form.
- Registration does not sign in or redirect unless the server-side model validation succeeds.

2. SuperAdmin access denial
- Added explicit DenyAccess and RestoreAccess actions.
- Denying access suspends the target account through the existing audited account-administration workflow.
- Existing protections remain: cannot deny own access; last active SuperAdmin cannot be disabled.
- No database schema changes.

3. Service editing validation
- Added explicit title and description checks, package title/price/delivery/features checks.
- Added field-level validation messages and browser validation feedback for invalid fields.
- Validation runs on the server before changes are saved.

No database models, migrations, connection strings or DB schema were intentionally changed.
