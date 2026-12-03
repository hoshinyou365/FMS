FMS Monetization Plan (recommended design)

The current project uses a manual payment-submission and administrator-verification workflow for project payments. A commission can be calculated and recorded when a project payment is verified, but automatic collection/payout requires a supported payment gateway and merchant account. Do not mark a payment as paid or release funds based only on a browser-side calculation.

Recommended revenue streams:

1. Project commission (core revenue)
- Charge a platform fee on each verified project payment.
- Suggested pilot rate: 8% of the verified payment amount, configurable by an administrator.
- Store gross amount, commission rate, commission amount, and freelancer net amount as a financial snapshot for every verified payment.
- For milestone payments, calculate commission separately for each verified instalment. Never calculate it again when the same payment is re-opened or reviewed.
- Show the fee breakdown to both parties before they confirm payment terms.

2. Promoted services (paid advertising)
- Treat promoted/featured service placement as the first advertising product instead of adding distracting third-party banner ads.
- Freelancer selects one of their active services, a promotion duration, and a package; payment remains Pending until verified.
- After verification, show a clearly labelled “Sponsored” or “Featured” service in the homepage/service catalogue for the purchased period.
- Suggested pilot packages: RM10 for 7 days; RM25 for 30 days. Admin can pause a promotion if the service is inactive or violates platform rules.

3. Freelancer subscription
- Free: publish a limited number of active services and submit job applications using normal platform features.
- Pro (suggested RM29/month): more active service listings, profile highlight, service performance insights, and a small monthly promotion credit.
- Premium (suggested RM59/month): higher listing limits, stronger profile visibility, more promotion credits, and advanced analytics.
- Keep paid promotion separate from subscription so users understand exactly what they are paying for. Subscription benefits must be enforceable in the app, not just displayed as marketing text.

Implementation notes:
- These are proposed starter prices, not final prices. Make rates and package values configurable rather than hard-coded.
- The existing project uses manual transfer references and administrator verification. A real automated checkout, recurring subscription billing, refunds, and payouts need a selected payment gateway (for example, a Malaysian-supported provider) and its server-side webhook verification.
- Do not implement fake payment success. Keep every purchase Pending until trusted server-side verification is completed.
- The current update only adds public open-job cards to the homepage. Monetization database tables, checkout, subscription entitlements, promotion scheduling, and commission ledger should be implemented as a separate, reviewed change after payment provider and business rules are confirmed.
