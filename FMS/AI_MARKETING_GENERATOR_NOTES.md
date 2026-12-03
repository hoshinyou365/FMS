# AI Marketing Content Generator

- Added a freelancer-only `/MarketingContent` page and POST generation endpoint.
- Uses the existing `Gemini:ApiKey` configuration and named `Gemini` HttpClient; no new provider or database table is required.
- Inputs: topic, service description, platform, tone, goal and optional call to action.
- Prompt instructs the model to use only supplied facts and not invent prices, discounts, credentials, results or testimonials.
- Generated content is displayed for review and copying; it is not automatically published.
- Added per-user rate limiting: 5 generation requests per 10 minutes.
- Added a shortcut from the freelancer's My Services page.

Configuration: set `Gemini:ApiKey` using .NET user secrets or an environment variable. Do not commit API keys to appsettings.json.

No database schema or migration changes were made for this feature.
