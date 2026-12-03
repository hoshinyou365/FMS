FMS MONETIZATION IMPLEMENTATION

Implemented with manual bank transfer references and administrator verification.

1. Project commission: AdminController records one PlatformCommission row for each successfully verified ProjectPayment. The commission is 8% of that verified payment amount. Existing client payment amount and freelancer agreed amount are unchanged. This is an accounting/commission receivable record only; no automated freelancer payout or deduction is implemented.
2. Paid service promotion: Freelancer submits a 7-day RM10 or 30-day RM25 promotion request with transfer reference. Admin verifies/rejects at /AdminMonetization. Verified promotions appear first in the public service catalogue while active.
3. Freelancer subscriptions: Freelancer submits Pro RM29/30 days or Premium RM59/30 days with transfer reference. Admin verifies/rejects at /AdminMonetization. Subscription dates are recorded; renewals are manual, not recurring.

Important: Apply the new EF Core migration on a BACKUP of the existing FMS database. Startup already calls Database.MigrateAsync(), so the new migration will be applied when the app starts. Verify the payment transfer independently before clicking Verify.

Plan benefits are currently descriptive UI only. Enforce tier-specific limits/features (such as extra service slots, analytics, or promotion credits) in a later feature pass before advertising them as operational benefits. The current subscription record tracks plan and validity only.

Commission collection/payout: FMS currently has no freelancer payout workflow. The commission ledger records amounts owed to the platform; it does not automatically collect commission from the freelancer. A real production marketplace should define whether the client pays a platform fee or the freelancer remits commission, and should implement reconciliation/payout handling before launch.
