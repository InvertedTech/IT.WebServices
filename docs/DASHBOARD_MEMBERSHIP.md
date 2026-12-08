# Membership dashboard

Admin endpoints (Dashboard service) for membership growth, retention and subscriber activity.

| Endpoint | Purpose | Roles |
|---|---|---|
| `GET /api/admin/dashboard/membership` | Report: summary vs previous period, WoW, MoM, trend series, tier breakdown | admin, owner, service, bot |
| `GET /api/admin/dashboard/members` | Member list with filters (status, tier, search, joined dates, returning only), paged | admin, owner, service |
| `GET /api/admin/dashboard/members/{UserID}` | One member's subscriptions, payments, memberships and lifecycle timeline | admin, owner, service |
| `GET /api/admin/dashboard/membership/export` | Report as .xlsx (base64 `Data` over gRPC/JSON) | admin, owner, service |
| `GET /api/admin/dashboard/members/{UserID}/export` | Member history as .xlsx (base64) | admin, owner, service |
| `GET /api/admin/dashboard/export/membership.xlsx` | Direct download of the report workbook | admin, owner, service |
| `GET /api/admin/dashboard/export/members/{userId}.xlsx` | Direct download of a member workbook | admin, owner, service |

Report query parameters: `Range` (30 days, 3/6 months, 1 year, all time) or `StartUTC`/`EndUTC` for a custom
range (whole UTC days, end inclusive), `Granularity` (day/week/month; automatic if unset), `PlanId` (tier filter).
The download URL takes `range=30d|3m|6m|1y|all`, `start=YYYY-MM-DD`, `end=YYYY-MM-DD`,
`granularity=day|week|month`, `planId`, `excludeMembers=true`.

Report workbook sheets: Summary (period / WoW / MoM side by side), Daily/Weekly/Monthly trend, By tier,
Members, Definitions. Member workbook: Member, Memberships, Subscriptions, Payments, Timeline.

## How memberships are derived

Data: `Payment_Generic_Subscription` (Stripe, PayPal, Fortis), `Payment_Manual_Subscription` (comps) and completed
`Payment_Generic_Payment` rows. Code: `Dashboard/services/Membership/MembershipLedger.cs`.

A subscription grants access from `CreatedOnUTC` until:

- **canceled**: the later of `CanceledOnUTC` and its last `PaidThruUTC`
- **stopped** (status 3): its last `PaidThruUTC` (else `ModifiedOnUTC`)
- **still marked active/paused but renewals stopped**: its last `PaidThruUTC`, once that is more than 7 days ago
- otherwise it is ongoing

Pending/unknown subscriptions with no completed payment never count. A user's subscriptions that overlap,
or restart within 1 day, form one **membership**. A later membership after a gap is a **resubscription**.

Tier = the highest configured subscription tier (Settings → Subscription → Tiers) whose price the subscription
amount meets; anything cheaper is "Other". `PlanId` is the tier price in cents (or `other`).

## Metrics

All counts are distinct users unless noted. For a period `[start, end)`:

- **Active at start / end**: members with access at that instant (end = now for a period in progress)
- **New subscribers**: first-ever membership started in the period
- **Returning subscribers / Resubscriptions**: lapsed members who came back (users / membership restarts)
- **New subscription records**: every subscription created, including plan changes and processor switches
- **Cancellations**: subscriptions canceled (access can continue to the paid-thru date)
- **Expired**: memberships whose access ended
- **Net growth**: active at end − active at start (= new + resubscriptions − expired)
- **Churn rate**: share of members active at the start without access at the end; **retention** = 1 − churn
- **MRR (end)**: monthly amount of each member's current subscription, summed over members with access at the
  end (one subscription per member; when a member has overlapping subscriptions, the highest-priced active one
  counts, the same one that decides their tier). Excludes never-paid subscriptions, like Active.
- **Revenue**: completed payments in the period (before tax)

Comparisons: *Summary* compares with the equal-length period immediately before. *WoW* compares this week
(Monday start) to date with last week up to the same point; *MoM* this month to date with last month up to the
same point. Series points compare with the bucket before. Percent changes are relative; churn and retention
changes are in percentage points.

The ledger is rebuilt from SQL at most every 2 minutes and is shared by all dashboard requests.
