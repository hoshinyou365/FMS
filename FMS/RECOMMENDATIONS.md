# Freelancer recommendations

Clients can open **Find recommended freelancers** from an open job, or publish a job to go straight to recommendations. Refine requirements, save, and refresh to see up to five matches. Inviting a freelancer creates one notification linked to the existing project and proposal workflow. It does not hire anyone automatically. Closed, cancelled, hired, and other customers' projects are inaccessible to these endpoints.

Freelancers maintain their summary, experience, skills, hourly rate, availability, experience level, working languages, and time zone at `/Freelancers/MatchingProfile`, linked from **Profile settings**. Existing active services, service tags, and portfolio records also supply evidence. Experience and availability are self-reported.

## Run and database changes

Use the repository's .NET 10 SDK and SQL Server LocalDB setup:

```powershell
dotnet restore FMS.slnx
dotnet run --project FMS/FMS.csproj
```

Startup applies the additive `20261125123144_FreelancerRecommendations` migration, following the existing application convention. It adds optional matching fields to jobs and freelancer profiles, a category foreign key, and a budget/duration/experience check constraint. Existing jobs and profiles continue to work without filling in the optional fields. Migration rollback removes the new matching fields, preserving the original jobs and profiles. `DBDesignTimeFactory` lets EF generate migrations without starting the web host or its background services.

## Semantic matching configuration

Deterministic matching works immediately without an API key. To enable server-side OpenAI embeddings, set environment variables in the process that launches FMS:

```powershell
$env:Recommendations__EnableSemanticMatching = 'true'
$env:Recommendations__ApiKey = '<your server-side API key>'
dotnet run --project FMS/FMS.csproj
```

Use a secret manager or deployment environment for the key; do not put it in source control or browser code. `Recommendations:EmbeddingModel` defaults to `text-embedding-3-small`. `TimeoutSeconds` defaults to 10 and must be between 1 and 30. Enable external matching only when your deployment is configured to send professional profile and project text to that provider.

The integration uses [OpenAI's embeddings API](https://developers.openai.com/api/reference/resources/embeddings/methods/create). It sends professional text as embedding input, with no generative prompt or tool execution. Account names, IDs, email/phone fields, photos, credentials, language, and time-zone fields are omitted from embedding inputs. Email addresses, phone-like strings, and URLs found inside free text are redacted. Professional free text can still contain personal details entered by users; keep those fields focused on work. Inputs are limited to 2,400 characters each, balanced across skills, summary, experience, services, and portfolio evidence. Portfolio URLs are never fetched.

Vectors are cached by a hash of model and minimized content for six hours in a bounded 2,000-entry memory cache. Requests are batched in groups of 24 under a single timeout. API failure, timeout, incomplete/malformed responses, invalid vectors, or missing configuration switch the whole ranking to deterministic matching; scores from different modes are never mixed. Responses identify the actual matching mode. Refresh requests have a per-customer limit of ten per minute in the application host. The initial implementation evaluates all active freelancer profiles; a large marketplace should add a searchable vector index and load testing before scaling this query pattern.

## Eligibility and scoring

Rules run before ranking:

- The freelancer must have an active freelancer account and be marked available for new projects.
- A selected category requires an active service in that category.
- Languages and time zone, when supplied, are explicit requirements. Every language must be declared; time zone IDs must match. These reflect working requirements, not nationality or location inference.
- Skills influence ranking by default. **Every listed skill** requires an exact declared skill or service-tag match after case normalization and documented aliases such as SEO/search engine optimization.
- **Maximum budget** and **deadline** become hard constraints only when their confirmation checkboxes are selected. Unknown evidence cannot satisfy a hard constraint. The same published service or existing project proposal must satisfy both constraints. A submitted proposal takes precedence over generic services.
- Delivery assumes work starts on the current UTC date. Expired deadlines yield no eligible matches. Expected duration is a ranking preference, not a workload or capacity prediction.

Defaults under `Recommendations:Weights`:

| Criterion | Weight | Evidence |
| --- | ---: | --- |
| Relevance | 35 | Cosine similarity of embeddings, or deterministic keyword overlap |
| Skills | 25 | Fraction of requested skills declared on the profile or active service tags |
| Category | 10 | Active service in the required category |
| Budget | 10 | Published service or actual proposal price versus project budget |
| Delivery | 10 | Published/proposed delivery versus deadline and expected duration |
| Experience | 5 | Self-reported level compared with the preferred level |
| Reputation | 5 | Visible purchase reviews and recorded completed projects |

Only criteria specified in the brief contribute, plus relevance and reputation. Scores are the weighted mean multiplied by 100, rounded and clamped to 0–100. Weights must be finite, non-negative, no more than 1,000 each, and include a positive relevance or skills weight. Ties use freelancer ID for repeatable refreshes. The score measures relevance; it is not a probability of successful delivery or an accuracy claim.

Skills use a small deterministic alias dictionary; semantic similarity can identify broader relevance but never invents confirmed skills. Budget uses project/service prices, never hourly rate multiplied by an assumed workload. A preferred minimum budget is a soft preference; lower prices remain eligible. A service price is indicative, and the cards ask clients to confirm scope in a proposal. The selected service supplies both the price and delivery shown on the card.

Missing criteria use a neutral internal contribution of 0.5 and remain explicitly unknown in the result. Missing reviews and project history are neutral. Review scores use a five-review neutral prior, and completion history has a small bounded contribution, keeping new freelancers competitive. Verified ratings include only visible, non-deleted reviews on completed orders with a successful payment and an active service/account. Completed projects count distinct completed service orders plus hired jobs with at least one non-cancelled milestone and all non-cancelled milestones approved. No rating is fabricated from the legacy cached profile-rating field.

Explanations and uncertainty messages use deterministic templates built from database evidence. No model writes claims about freelancers. Account demographic fields and personal contact information are not ranking criteria. No behavior tracking or inferred sensitive characteristics are used. Exclusion counts show the first unmet rule for each otherwise active account.

## Endpoints and UI

| Route | Method | Behavior |
| --- | --- | --- |
| `/Recommendations/Index/{jobId}` | GET | Owner-only recommendation page and requirements form |
| `/Recommendations/Refine/{jobId}` | POST | Validate and save the owner's open project brief |
| `/Recommendations/Results/{jobId}` | POST | Top five results, mode, eligible count, and exclusion reasons |
| `/Recommendations/Invite/{jobId}` | POST | Recheck eligibility and create an idempotent invitation notification |
| `/Freelancers/MatchingProfile` | GET/POST | Freelancer's own professional profile |

All POST routes require anti-forgery tokens; account ownership comes from authentication claims. Recommendation responses are not cacheable in the browser. API credentials and provider error bodies never appear in client responses or application logs. UI content uses Razor encoding or DOM `textContent`, and the page includes loading/error/empty states, keyboard focus indicators, live status updates, and responsive cards. Unsaved refinements must be saved before refreshing or inviting. Explicit invitation clicks are required; loading recommendations sends no invitations.

The shared notification bell now degrades gracefully on database failures so it cannot prevent friendly error pages from rendering.

## Verification

The existing executable HTTP/LocalDB check runner includes recommendation checks and uses only a uniquely named temporary test database, never `FMS_DB`:

```powershell
dotnet run --project tests/FMS.Enquiries.Checks/FMS.Enquiries.Checks.csproj
```

Run focused checks without SQL or external API access:

```powershell
dotnet run --project tests/FMS.Enquiries.Checks/FMS.Enquiries.Checks.csproj -- --recommendation-unit
```

Coverage includes skill aliases, ranking, eligibility, contradictory price/delivery evidence, missing data, newcomer handling, input validation, embedding caching and response ordering, AI failures/timeouts/cancellation, role/ownership enforcement, anti-forgery, top-five deterministic refreshes, invitation idempotency and revalidation, profile updates, and migration apply/rollback. Embedding tests use synthetic credentials and an in-memory HTTP handler; they incur no API calls.
