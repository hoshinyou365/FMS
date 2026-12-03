FMS MERGED PROJECT

This package uses your uploaded original FMS.zip as the base and merges the source files from FMS_Improved_AI_Marketing_Generator_SLNX(1).zip.

Preserved:
- Original FMS.slnx and FMS.csproj
- Original database files FMS_DB.mdf and FMS_DB_log.ldf
- Existing source files not changed by the improved package

Merged additions include the AI Marketing Content Generator, Gemini service, monetisation controllers/models/views, homepage and marketplace updates, workspace/detail/review styling, and supporting files.

Safety adjustments:
- The monetisation migration source files are named 20261203164920_AddFmsMonetization to match the migration ID already shown in your database history. The Designer migration attribute is also 20261203164920_AddFmsMonetization. The migration Up() still creates the three monetisation tables on a fresh database; an existing database that already records this migration should skip it.
- AI rate limiting is applied only to the Generate POST action, not the page-opening GET action.
- Original MDF/LDF database files were preserved and not overwritten.

IMPORTANT:
- Back up your database before running the project.
- Do not delete or drop any tables.
- Set Gemini:ApiKey using .NET user-secrets or an environment variable. Do not put the key in source control.
- Open FMS.slnx in Visual Studio. Build and run locally. This environment did not have the .NET SDK installed, so a .NET build could not be executed here.
