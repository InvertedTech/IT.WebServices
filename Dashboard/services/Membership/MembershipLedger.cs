using IT.WebServices.Dashboard.Services.Helpers;
using IT.WebServices.Fragments.Dashboard;
using Google.Protobuf.WellKnownTypes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IT.WebServices.Dashboard.Services.Membership
{
    // ---- raw rows loaded from SQL ----

    public sealed class SubscriptionRow
    {
        public string SubscriptionId { get; init; }
        public string UserId { get; init; }
        public string Processor { get; init; }                 // fortis, paypal, stripe, manual
        public string ProcessorSubscriptionId { get; init; }
        public int Status { get; init; }                       // SubscriptionStatus
        public long AmountCents { get; init; }
        public DateTime CreatedOnUTC { get; init; }
        public DateTime? CanceledOnUTC { get; init; }
        public DateTime? ModifiedOnUTC { get; init; }
        public DateTime? LastPaidThruUTC { get; init; }        // latest completed payment
        public DateTime? LastPaidOnUTC { get; init; }
        public long PaidCents { get; init; }
        public int PaymentCount { get; init; }
    }

    public sealed class UserRow
    {
        public string UserId { get; init; }
        public string UserName { get; init; }
        public string DisplayName { get; init; }
        public string Email { get; init; }
    }

    public sealed class DailyRevenueRow
    {
        public DateTime Day { get; init; }
        public long AmountCents { get; init; }                 // per-payment amount (for tier mapping)
        public long RevenueCents { get; init; }
    }

    // ---- derived model ----

    public sealed class LedgerSubscription
    {
        public SubscriptionRow Row { get; init; }
        public TierInfo Tier { get; init; }
        public bool Counts { get; init; }                      // ever granted access
        public DateTime Start { get; init; }
        public DateTime? End { get; init; }                    // access end, null = ongoing

        public bool ActiveAt(DateTime t) => Counts && Start <= t && (End == null || t < End.Value);
    }

    public sealed class LedgerSpell
    {
        public int Index { get; set; }                         // 0 = first membership
        public DateTime Start { get; set; }
        public DateTime? End { get; set; }                     // null = ongoing
        public List<LedgerSubscription> Subs { get; } = new();
        public TierInfo StartTier { get; set; }
        public TierInfo EndTier { get; set; }                  // null while ongoing

        public bool Covers(DateTime t) => Start <= t && (End == null || t < End.Value);

        public TierInfo TierAt(DateTime t) => CurrentSubscriptionAt(t).Tier;

        // The one subscription that represents this membership at t: the highest-priced active one
        // (overlaps happen during plan changes, processor switches and stale never-closed rows).
        // Both the member's tier and their MRR come from this subscription, so they always agree.
        public LedgerSubscription CurrentSubscriptionAt(DateTime t)
        {
            LedgerSubscription best = null;
            foreach (var s in Subs)
                if (s.ActiveAt(t) && (best == null || s.Row.AmountCents > best.Row.AmountCents))
                    best = s;

            // In a merged gap no subscription is active: use the latest one started so far
            if (best == null)
                foreach (var s in Subs)
                    if (s.Start <= t && (best == null || s.Start > best.Start || (s.Start == best.Start && s.Row.AmountCents > best.Row.AmountCents)))
                        best = s;

            return best ?? Subs[0];
        }
    }

    public sealed class LedgerMember
    {
        public string UserId { get; init; }
        public UserRow User { get; set; }
        public List<LedgerSubscription> Subscriptions { get; } = new();
        public List<LedgerSpell> Spells { get; } = new();

        public LedgerSpell SpellAt(DateTime t)
        {
            foreach (var sp in Spells)
                if (sp.Covers(t))
                    return sp;
            return null;
        }

        // Monthly recurring amount at t: the current subscription of the membership covering t, counted once.
        // Summing every subscription active at t over-counts members whose old rows were never closed.
        public long RecurringCentsAt(DateTime t)
            => SpellAt(t)?.CurrentSubscriptionAt(t).Row.AmountCents ?? 0;
    }

    public sealed class MembershipLedger
    {
        // An active subscription whose last paid-thru is older than this has lapsed (failed renewals)
        public const int PAST_DUE_GRACE_DAYS = 7;
        // Re-subscribing within this gap continues the same membership (card updates, processor switches)
        public static readonly TimeSpan MERGE_GAP = TimeSpan.FromDays(1);

        public DateTime BuiltAtUTC { get; private init; }
        public TierResolver Tiers { get; private init; }
        public IReadOnlyDictionary<string, LedgerMember> Members { get; private init; }
        public IReadOnlyList<LedgerMember> MemberList { get; private init; }     // members with at least one membership
        public DateTime? EarliestStartUTC { get; private init; }
        public IReadOnlyDictionary<DateTime, List<DailyRevenueRow>> DailyRevenue { get; private init; }

        public static MembershipLedger Build(
            IEnumerable<SubscriptionRow> subscriptions,
            IEnumerable<UserRow> users,
            IEnumerable<DailyRevenueRow> dailyRevenue,
            TierResolver tiers,
            DateTime now)
        {
            var members = new Dictionary<string, LedgerMember>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in subscriptions)
            {
                if (string.IsNullOrWhiteSpace(row.UserId))
                    continue;

                if (!members.TryGetValue(row.UserId, out var m))
                {
                    m = new LedgerMember { UserId = row.UserId };
                    members[row.UserId] = m;
                }

                var (counts, start, end) = AccessWindow(row, now);
                m.Subscriptions.Add(new LedgerSubscription
                {
                    Row = row,
                    Tier = tiers.Resolve(row.AmountCents),
                    Counts = counts,
                    Start = start,
                    End = end,
                });
            }

            foreach (var u in users)
                if (u?.UserId != null && members.TryGetValue(u.UserId, out var m))
                    m.User = u;

            foreach (var m in members.Values)
            {
                m.Subscriptions.Sort((x, y) => x.Start.CompareTo(y.Start));
                BuildSpells(m);
            }

            var withMemberships = members.Values.Where(m => m.Spells.Count > 0).ToList();

            return new MembershipLedger
            {
                BuiltAtUTC = now,
                Tiers = tiers,
                Members = members,
                MemberList = withMemberships,
                EarliestStartUTC = withMemberships.Count > 0 ? withMemberships.Min(m => m.Spells[0].Start) : null,
                DailyRevenue = dailyRevenue
                    .GroupBy(r => r.Day)
                    .ToDictionary(g => g.Key, g => g.ToList()),
            };
        }

        private static (bool Counts, DateTime Start, DateTime? End) AccessWindow(SubscriptionRow r, DateTime now)
        {
            var isManual = r.Processor == "manual";
            // Pending / unknown subscriptions that were never paid never granted access
            var counts = isManual || r.PaymentCount > 0 || r.Status == 2 || r.Status == 3 || r.Status == 4;

            var start = r.CreatedOnUTC;
            DateTime? end = null;

            if (r.CanceledOnUTC.HasValue)
            {
                // Canceled: access runs to the paid-thru date if that is later
                end = Max(r.CanceledOnUTC.Value, r.LastPaidThruUTC ?? r.CanceledOnUTC.Value);
            }
            else if (!isManual && r.Status == 3)
            {
                end = r.LastPaidThruUTC ?? r.ModifiedOnUTC ?? r.CreatedOnUTC;
            }
            else if (!isManual && r.LastPaidThruUTC.HasValue && r.LastPaidThruUTC.Value.AddDays(PAST_DUE_GRACE_DAYS) < now)
            {
                // Still marked active/paused but renewals stopped arriving
                end = r.LastPaidThruUTC.Value;
            }

            if (end.HasValue && end.Value <= start)
                counts = false;   // never had any access time

            return (counts, start, end);
        }

        private static void BuildSpells(LedgerMember m)
        {
            LedgerSpell cur = null;
            foreach (var s in m.Subscriptions)
            {
                if (!s.Counts)
                    continue;

                if (cur != null && (cur.End == null || s.Start <= cur.End.Value + MERGE_GAP))
                {
                    cur.Subs.Add(s);
                    cur.End = (cur.End == null || s.End == null) ? null : Max(cur.End.Value, s.End.Value);
                }
                else
                {
                    cur = new LedgerSpell { Index = m.Spells.Count, Start = s.Start, End = s.End };
                    cur.Subs.Add(s);
                    m.Spells.Add(cur);
                }
            }

            foreach (var sp in m.Spells)
            {
                sp.StartTier = sp.TierAt(sp.Start);
                sp.EndTier = sp.End.HasValue ? sp.TierAt(sp.End.Value.AddSeconds(-1)) : null;
            }
        }

        // Metrics for [start, end). Events are counted in (start, effectiveEnd] so that adjacent periods
        // never double count and ActiveAtEnd - ActiveAtStart == NewSubscribers + Resubscriptions - Expirations.
        // RevenueCents is filled in by the caller.
        public MembershipPeriodMetrics Compute(DateTime start, DateTime end, string planId, DateTime now)
        {
            var eff = end < now ? end : now;
            if (eff < start)
                eff = start;

            var filter = !string.IsNullOrEmpty(planId);

            long activeStart = 0, activeEnd = 0, lost = 0, newSubscribers = 0, resubscriptions = 0,
                 returning = 0, newSubscriptions = 0, cancellations = 0, expirations = 0, mrr = 0;

            foreach (var m in MemberList)
            {
                var spA = m.SpellAt(start);
                var spB = m.SpellAt(eff);
                var inA = spA != null && (!filter || spA.TierAt(start).PlanId == planId);
                var inB = spB != null && (!filter || spB.TierAt(eff).PlanId == planId);

                if (inA) activeStart++;
                if (inB)
                {
                    activeEnd++;
                    mrr += spB.CurrentSubscriptionAt(eff).Row.AmountCents;
                }
                if (inA && !inB) lost++;

                var returned = false;
                foreach (var sp in m.Spells)
                {
                    if (sp.Start > start && sp.Start <= eff && (!filter || sp.StartTier.PlanId == planId))
                    {
                        if (sp.Index == 0)
                            newSubscribers++;
                        else
                        {
                            resubscriptions++;
                            returned = true;
                        }
                    }

                    if (sp.End.HasValue && sp.End.Value > start && sp.End.Value <= eff && (!filter || sp.EndTier.PlanId == planId))
                        expirations++;
                }
                if (returned) returning++;

                foreach (var s in m.Subscriptions)
                {
                    if (!s.Counts || (filter && s.Tier.PlanId != planId))
                        continue;

                    if (s.Row.CreatedOnUTC > start && s.Row.CreatedOnUTC <= eff)
                        newSubscriptions++;

                    if (s.Row.CanceledOnUTC is DateTime c && c > start && c <= eff)
                        cancellations++;
                }
            }

            var churn = activeStart > 0 ? (double)lost / activeStart : 0;

            return new MembershipPeriodMetrics
            {
                Period = new DateRange { Start = Ts(start), End = Ts(end) },
                ActiveAtStart = activeStart,
                ActiveAtEnd = activeEnd,
                NewSubscribers = newSubscribers,
                ReturningSubscribers = returning,
                Resubscriptions = resubscriptions,
                NewSubscriptions = newSubscriptions,
                Cancellations = cancellations,
                Expirations = expirations,
                NetGrowth = activeEnd - activeStart,
                ChurnRate = churn,
                RetentionRate = activeStart > 0 ? 1 - churn : 0,
                MrrCentsAtEnd = mrr,
                IsPartial = end > now,
            };
        }

        // Completed payments in whole UTC days [start, end); null when the range is not day aligned
        public long? DailyRevenueCents(DateTime start, DateTime end, string planId)
        {
            if (start.TimeOfDay != TimeSpan.Zero || end.TimeOfDay != TimeSpan.Zero)
                return null;

            var filter = !string.IsNullOrEmpty(planId);
            long total = 0;
            for (var day = start; day < end; day = day.AddDays(1))
            {
                if (!DailyRevenue.TryGetValue(day, out var rows))
                    continue;

                foreach (var r in rows)
                    if (!filter || Tiers.Resolve(r.AmountCents).PlanId == planId)
                        total += r.RevenueCents;
            }
            return total;
        }

        public static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

        public static Timestamp Ts(DateTime d) => Timestamp.FromDateTime(DateTime.SpecifyKind(d, DateTimeKind.Utc));
    }
}
