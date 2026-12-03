FMS WORKSPACE, DETAILS & REVIEWS UI UPDATE

Updated from the supplied FMS_Marketplace_UI_Fixed_SLNX project.

Changes
- Added a modern shared Project Workspace presentation with role-aware Client View / Freelancer View headings and overview cards for project status, progress, step count, and agreed amount.
- Restyled workspace panels, progress bar, step cards, forms, contract panel, final submission area, and review cards while retaining the existing Razor forms, routes, authorization checks, and workflow logic.
- Added a direct "Go to Project Workspace" action to each customer job-list card once a freelancer has been hired.
- Applied a consistent modern visual layer to Job Details, public Freelancer Details, and the Reviews page/list.
- Loaded the new stylesheets after the existing global FMS styles so the new presentation is not overwritten.
- Kept the existing FMS.slnx solution file and folder structure.

Safety / compatibility
- No database schema, migration, model, controller workflow, payment logic, review rules, or authorization logic was intentionally changed.
- The workspace remains restricted by the existing JobsController.Workspace ownership checks to the job's client and hired freelancer.
- Existing antiforgery tokens and form actions were preserved.

Validation
- Verified the expected views, stylesheet references, and customer workspace link in the source package.
- A .NET build/browser test could not be run in this environment because the dotnet CLI is not installed. Please build and run the solution in Visual Studio to confirm in your local environment.
