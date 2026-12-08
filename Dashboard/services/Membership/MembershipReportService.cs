using Google.Protobuf.WellKnownTypes;
using IT.WebServices.Dashboard.Services.Data;
using IT.WebServices.Dashboard.Services.Helpers;
using IT.WebServices.Fragments.Dashboard;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static IT.WebServices.Dashboard.Services.Membership.MembershipLedger;

namespace IT.WebServices.Dashboard.Services.Membership
{
    // Turns the membership ledger into the dashboard's report, member list and member history.
    public class MembershipReportService
    {
        private const int DEFAULT_PAGE_SIZE = 50;
        private const int MAX_PAGE_SIZE = 500;
        private const int MAX_BUCKETS = 400;

        private readonly IMembershipDataProvider data;

        public MembershipReportService(IMembershipDataProvider data)
        {
            this.data = data;
        }

        // ================================================================== report

        public async Task<MembershipReport> BuildReport(GetMembershipReportRequest request)
        {
            request ??= new GetMembershipReportRequest();
            var ledger = await data.GetLedger();
            var now = DateTime.UtcNow;
            var planId = (request.PlanId ?? "").Trim();

            var (start, end, range) = ResolveRange(request, ledger, now);
            var granularity = ResolveGranularity(request.Granularity, start, end);
            start = AlignDown(start, granularity);

            var report = new MembershipReport
            {
                Range = range,
                Granularity = granularity,
                PlanIdFilter = planId,
            };

            // Summary: report period vs the equal-length period right before it
            var length = end - start;
            report.Summary = await Compare(ledger, start, end, start - length, start, planId, now);

            // Week-over-week / month-over-month, to date vs the same point of the previous period
            var today = now.Date;
            var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            report.WeekOverWeek = await Compare(ledger, weekStart, now, weekStart.AddDays(-7), now.AddDays(-7), planId, now);
            report.WeekOverWeek.Current.IsPartial = true;

            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            report.MonthOverMonth = await Compare(ledger, monthStart, now, monthStart.AddMonths(-1), now.AddMonths(-1), planId, now);
            report.MonthOverMonth.Current.IsPartial = true;

            // Series
            var previous = await Metrics(ledger, Step(start, granularity, -1), start, planId, now);
            for (var cursor = start; cursor < end;)
            {
                var next = Step(cursor, granularity, 1);
                var bucketEnd = next < end ? next : end;
                var metrics = await Metrics(ledger, cursor, bucketEnd, planId, now);
                report.Points.Add(new MembershipSeriesPoint
                {
                    Metrics = metrics,
                    ChangeFromPrevious = Changes(metrics, previous),
                });
                previous = metrics;
                cursor = next;
            }

            // Tier breakdown over the report period
            var totalActive = report.Summary.Current.ActiveAtEnd;
            var tiers = ledger.Tiers.Tiers.ToList();
            tiers.Add(TierResolver.Other);
            foreach (var tier in tiers)
            {
                if (planId != "" && tier.PlanId != planId)
                    continue;

                var metrics = await Metrics(ledger, start, end, tier.PlanId, now);
                if (tier.PlanId == TierResolver.OTHER_PLAN_ID && IsEmpty(metrics))
                    continue;

                report.Tiers.Add(new MembershipTierBreakdown
                {
                    PlanId = tier.PlanId,
                    PlanName = tier.PlanName,
                    TierAmountCents = tier.AmountCents,
                    Metrics = metrics,
                    ShareOfActiveAtEnd = totalActive > 0 ? (double)metrics.ActiveAtEnd / totalActive : 0,
                });
            }

            return report;
        }

        private async Task<MembershipComparison> Compare(MembershipLedger ledger, DateTime curStart, DateTime curEnd,
            DateTime prevStart, DateTime prevEnd, string planId, DateTime now)
        {
            var current = await Metrics(ledger, curStart, curEnd, planId, now);
            var previous = await Metrics(ledger, prevStart, prevEnd, planId, now);
            return new MembershipComparison
            {
                Current = current,
                Previous = previous,
                Change = Changes(current, previous),
            };
        }

        private async Task<MembershipPeriodMetrics> Metrics(MembershipLedger ledger, DateTime start, DateTime end, string planId, DateTime now)
        {
            var metrics = ledger.Compute(start, end, planId, now);
            metrics.RevenueCents = await data.GetRevenueCents(ledger, start, end, planId);
            return metrics;
        }

        public static MembershipMetricChanges Changes(MembershipPeriodMetrics cur, MembershipPeriodMetrics prev)
        {
            static double Pct(long c, long p) => CalculationHelper.CalcPercentageChange(c, p);
            return new MembershipMetricChanges
            {
                ActiveAtEndPercent = Pct(cur.ActiveAtEnd, prev.ActiveAtEnd),
                NewSubscribersPercent = Pct(cur.NewSubscribers, prev.NewSubscribers),
                ReturningSubscribersPercent = Pct(cur.ReturningSubscribers, prev.ReturningSubscribers),
                ResubscriptionsPercent = Pct(cur.Resubscriptions, prev.Resubscriptions),
                NewSubscriptionsPercent = Pct(cur.NewSubscriptions, prev.NewSubscriptions),
                CancellationsPercent = Pct(cur.Cancellations, prev.Cancellations),
                ExpirationsPercent = Pct(cur.Expirations, prev.Expirations),
                NetGrowthChange = cur.NetGrowth - prev.NetGrowth,
                ChurnRateChange = cur.ChurnRate - prev.ChurnRate,
                RetentionRateChange = cur.RetentionRate - prev.RetentionRate,
                MrrCentsAtEndPercent = Pct(cur.MrrCentsAtEnd, prev.MrrCentsAtEnd),
                RevenueCentsPercent = Pct(cur.RevenueCents, prev.RevenueCents),
            };
        }

        private static bool IsEmpty(MembershipPeriodMetrics m)
            => m.ActiveAtStart == 0 && m.ActiveAtEnd == 0 && m.NewSubscribers == 0 && m.Resubscriptions == 0
               && m.Expirations == 0 && m.NewSubscriptions == 0 && m.Cancellations == 0 && m.RevenueCents == 0;

        // Returns [start, end) on whole UTC days
        public static (DateTime Start, DateTime End, DashboardRange Range) ResolveRange(GetMembershipReportRequest request, MembershipLedger ledger, DateTime now)
        {
            var today = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc);
            var tomorrow = today.AddDays(1);

            if (request.StartUTC != null || request.EndUTC != null)
            {
                var end = request.EndUTC != null ? Day(request.EndUTC).AddDays(1) : tomorrow;
                if (end > tomorrow) end = tomorrow;
                var start = request.StartUTC != null ? Day(request.StartUTC) : end.AddDays(-30);
                if (start >= end) start = end.AddDays(-1);
                return (start, end, DashboardRange.Custom);
            }

            switch (request.Range)
            {
                case DashboardRange.Last3Months:
                    return (tomorrow.AddMonths(-3), tomorrow, DashboardRange.Last3Months);
                case DashboardRange.Last6Months:
                    return (tomorrow.AddMonths(-6), tomorrow, DashboardRange.Last6Months);
                case DashboardRange.Last1Year:
                    return (tomorrow.AddYears(-1), tomorrow, DashboardRange.Last1Year);
                case DashboardRange.AllTime:
                    var first = ledger.EarliestStartUTC.HasValue ? DateTime.SpecifyKind(ledger.EarliestStartUTC.Value.Date, DateTimeKind.Utc) : today;
                    return (first < today ? first : today, tomorrow, DashboardRange.AllTime);
                default:
                    return (tomorrow.AddDays(-30), tomorrow, DashboardRange.Last30Days);
            }
        }

        private static DateTime Day(Timestamp ts) => DateTime.SpecifyKind(ts.ToDateTime().Date, DateTimeKind.Utc);

        public static SeriesGranularity ResolveGranularity(SeriesGranularity requested, DateTime start, DateTime end)
        {
            var days = (end - start).TotalDays;
            var g = requested;
            if (g == SeriesGranularity.Unspecified)
                g = days <= 31 ? SeriesGranularity.Day : days <= 186 ? SeriesGranularity.Week : SeriesGranularity.Month;

            // Keep the series to a sensible number of buckets
            if (g == SeriesGranularity.Day && days > MAX_BUCKETS) g = SeriesGranularity.Week;
            if (g == SeriesGranularity.Week && days / 7 > MAX_BUCKETS) g = SeriesGranularity.Month;
            return g;
        }

        public static DateTime AlignDown(DateTime d, SeriesGranularity g) => g switch
        {
            SeriesGranularity.Week => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
            SeriesGranularity.Month => new DateTime(d.Year, d.Month, 1, 0, 0, 0, DateTimeKind.Utc),
            _ => d.Date,
        };

        public static DateTime Step(DateTime d, SeriesGranularity g, int n) => g switch
        {
            SeriesGranularity.Week => d.AddDays(7 * n),
            SeriesGranularity.Month => d.AddMonths(n),
            _ => d.AddDays(n),
        };

        // ================================================================== members

        public async Task<ListMembersResponse> ListMembers(ListMembersRequest request)
        {
            request ??= new ListMembersRequest();
            var ledger = await data.GetLedger();
            var now = DateTime.UtcNow;

            var pageSize = request.PageSize <= 0 ? DEFAULT_PAGE_SIZE : Math.Min(request.PageSize, MAX_PAGE_SIZE);
            var offset = Math.Max(request.PageOffset, 0);

            var matches = FilterMembers(ledger, now, request.Status, request.PlanId, request.Search,
                request.JoinedAfterUTC?.ToDateTime(), request.JoinedBeforeUTC?.ToDateTime(), request.ReturningOnly);

            var response = new ListMembersResponse
            {
                TotalCount = matches.Count,
                PageSize = pageSize,
                PageOffset = offset,
            };
            response.Members.AddRange(matches.Skip(offset).Take(pageSize));
            return response;
        }

        public async Task<List<MemberSummary>> AllMembers(string planId)
        {
            var ledger = await data.GetLedger();
            return FilterMembers(ledger, DateTime.UtcNow, MembershipStatus.Unspecified, planId, null, null, null, false);
        }

        private static List<MemberSummary> FilterMembers(MembershipLedger ledger, DateTime now, MembershipStatus status,
            string planId, string search, DateTime? joinedAfter, DateTime? joinedBefore, bool returningOnly)
        {
            planId = (planId ?? "").Trim();
            search = (search ?? "").Trim();

            IEnumerable<LedgerMember> members = ledger.MemberList;
            if (joinedAfter.HasValue)
                members = members.Where(m => m.Spells[0].Start >= joinedAfter.Value);
            if (joinedBefore.HasValue)
                members = members.Where(m => m.Spells[0].Start < joinedBefore.Value);
            if (returningOnly)
                members = members.Where(m => m.Spells.Count > 1);
            if (search != "")
                members = members.Where(m => Matches(m, search));

            IEnumerable<MemberSummary> summaries = members.Select(m => Describe(m, now));
            if (status != MembershipStatus.Unspecified)
                summaries = summaries.Where(s => s.Status == status);
            if (planId != "")
                summaries = summaries.Where(s => s.PlanId == planId);

            return summaries
                .OrderByDescending(s => s.MemberSinceUTC?.ToDateTime() ?? DateTime.MinValue)
                .ToList();
        }

        private static bool Matches(LedgerMember m, string search)
        {
            bool Has(string v) => !string.IsNullOrEmpty(v) && v.Contains(search, StringComparison.OrdinalIgnoreCase);
            return Has(m.UserId) || Has(m.User?.UserName) || Has(m.User?.DisplayName) || Has(m.User?.Email);
        }

        public static MemberSummary Describe(LedgerMember m, DateTime now)
        {
            var current = m.SpellAt(now);
            var last = m.Spells[m.Spells.Count - 1];
            var spell = current ?? last;

            MembershipStatus status;
            TierInfo tier;
            DateTime? accessEnds;
            if (current != null)
            {
                status = current.End.HasValue ? MembershipStatus.Canceling : MembershipStatus.Active;
                tier = current.TierAt(now);
                accessEnds = current.End;
            }
            else
            {
                status = MembershipStatus.Lapsed;
                tier = last.EndTier ?? last.StartTier;
                accessEnds = last.End;
            }

            double tenure = 0;
            foreach (var sp in m.Spells)
            {
                if (sp.Start >= now) continue;
                var e = sp.End.HasValue && sp.End.Value < now ? sp.End.Value : now;
                tenure += (e - sp.Start).TotalDays;
            }

            DateTime? lastPayment = null;
            long paid = 0;
            foreach (var s in m.Subscriptions)
            {
                paid += s.Row.PaidCents;
                if (s.Row.LastPaidOnUTC.HasValue && (lastPayment == null || s.Row.LastPaidOnUTC > lastPayment))
                    lastPayment = s.Row.LastPaidOnUTC;
            }

            var summary = new MemberSummary
            {
                UserID = m.UserId,
                UserName = m.User?.UserName ?? "",
                DisplayName = m.User?.DisplayName ?? "",
                Email = m.User?.Email ?? "",
                Status = status,
                PlanId = tier?.PlanId ?? "",
                PlanName = tier?.PlanName ?? "",
                CurrentAmountCents = current != null ? m.RecurringCentsAt(now) : 0,
                FirstSubscribedOnUTC = Ts(m.Spells[0].Start),
                MemberSinceUTC = Ts(spell.Start),
                TimesSubscribed = m.Spells.Count,
                TenureDays = (long)Math.Floor(tenure),
                TotalPaidCents = paid,
                SubscriptionCount = m.Subscriptions.Count,
            };
            if (accessEnds.HasValue) summary.AccessEndsOnUTC = Ts(accessEnds.Value);
            if (lastPayment.HasValue) summary.LastPaymentOnUTC = Ts(lastPayment.Value);
            return summary;
        }

        // ================================================================== member history

        public async Task<GetMemberHistoryResponse> GetMemberHistory(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return null;

            userId = userId.Trim();
            if (Guid.TryParse(userId, out var guid))
                userId = guid.ToString();

            var ledger = await data.GetLedger();
            if (!ledger.Members.TryGetValue(userId, out var m))
                return null;

            var now = DateTime.UtcNow;
            var payments = await data.GetPaymentsForUser(m.UserId, m.Subscriptions.Select(s => s.Row.SubscriptionId));

            var response = new GetMemberHistoryResponse();
            if (m.Spells.Count > 0)
                response.Member = Describe(m, now);
            else
                response.Member = new MemberSummary
                {
                    UserID = m.UserId,
                    UserName = m.User?.UserName ?? "",
                    DisplayName = m.User?.DisplayName ?? "",
                    Email = m.User?.Email ?? "",
                    Status = MembershipStatus.Unspecified,
                    SubscriptionCount = m.Subscriptions.Count,
                };

            foreach (var s in m.Subscriptions)
            {
                var sub = new MemberSubscription
                {
                    SubscriptionID = s.Row.SubscriptionId,
                    Processor = s.Row.Processor,
                    ProcessorSubscriptionID = s.Row.ProcessorSubscriptionId ?? "",
                    Status = SubscriptionStatusName(s.Row.Status),
                    AmountCents = s.Row.AmountCents,
                    PlanId = s.Tier.PlanId,
                    PlanName = s.Tier.PlanName,
                    CreatedOnUTC = Ts(s.Row.CreatedOnUTC),
                    CountsAsMembership = s.Counts,
                    TotalPaidCents = s.Row.PaidCents,
                };
                if (s.Row.CanceledOnUTC.HasValue) sub.CanceledOnUTC = Ts(s.Row.CanceledOnUTC.Value);
                if (s.Row.LastPaidThruUTC.HasValue) sub.PaidThruUTC = Ts(s.Row.LastPaidThruUTC.Value);
                if (s.Counts && s.End.HasValue) sub.AccessEndsOnUTC = Ts(s.End.Value);
                response.Subscriptions.Add(sub);
            }

            foreach (var p in payments)
            {
                var payment = new MemberPayment
                {
                    PaymentID = p.PaymentId,
                    SubscriptionID = p.SubscriptionId,
                    Status = PaymentStatusName(p.Status),
                    AmountCents = p.AmountCents,
                    TaxCents = p.TaxCents,
                    TotalCents = p.TotalCents,
                };
                if (p.CreatedOnUTC.HasValue) payment.CreatedOnUTC = Ts(p.CreatedOnUTC.Value);
                if (p.PaidOnUTC.HasValue) payment.PaidOnUTC = Ts(p.PaidOnUTC.Value);
                if (p.PaidThruUTC.HasValue) payment.PaidThruUTC = Ts(p.PaidThruUTC.Value);
                response.Payments.Add(payment);
            }

            foreach (var sp in m.Spells)
            {
                var ongoing = !sp.End.HasValue || sp.End.Value > now;
                var endForDuration = ongoing ? now : sp.End.Value;
                var spell = new MembershipSpell
                {
                    Number = sp.Index + 1,
                    StartUTC = Ts(sp.Start),
                    Ongoing = ongoing,
                    DurationDays = (long)Math.Max(0, Math.Floor((endForDuration - sp.Start).TotalDays)),
                    StartPlanName = sp.StartTier?.PlanName ?? "",
                    EndPlanName = (sp.EndTier ?? sp.TierAt(now))?.PlanName ?? "",
                };
                if (sp.End.HasValue) spell.EndUTC = Ts(sp.End.Value);
                response.Memberships.Add(spell);
            }

            response.Events.AddRange(BuildEvents(m, payments, now));
            return response;
        }

        private static IEnumerable<MemberLifecycleEvent> BuildEvents(LedgerMember m, List<PaymentRow> payments, DateTime now)
        {
            var events = new List<(DateTime On, int Order, MemberLifecycleEvent Event)>();

            void Add(DateTime on, int order, MemberEventType type, string description, string subscriptionId, long amountCents)
                => events.Add((on, order, new MemberLifecycleEvent
                {
                    OnUTC = Ts(on),
                    Type = type,
                    Description = description,
                    SubscriptionID = subscriptionId ?? "",
                    AmountCents = amountCents,
                }));

            foreach (var sp in m.Spells)
            {
                for (var i = 0; i < sp.Subs.Count; i++)
                {
                    var s = sp.Subs[i];
                    var what = $"{s.Tier.PlanName} ({Money(s.Row.AmountCents)}) via {s.Row.Processor}";
                    if (i == 0)
                    {
                        if (sp.Index == 0)
                            Add(s.Start, 0, MemberEventType.Joined, $"Joined: {what}", s.Row.SubscriptionId, s.Row.AmountCents);
                        else
                            Add(s.Start, 0, MemberEventType.Resubscribed, $"Resubscribed (membership #{sp.Index + 1}): {what}", s.Row.SubscriptionId, s.Row.AmountCents);
                    }
                    else
                    {
                        Add(s.Start, 0, MemberEventType.PlanChanged, $"Started subscription: {what}", s.Row.SubscriptionId, s.Row.AmountCents);
                    }
                }

                if (sp.End.HasValue && sp.End.Value <= now)
                    Add(sp.End.Value, 3, MemberEventType.Expired, $"Membership #{sp.Index + 1} lapsed", null, 0);
            }

            foreach (var s in m.Subscriptions)
            {
                if (s.Row.CanceledOnUTC.HasValue)
                {
                    var until = s.End.HasValue && s.End.Value > s.Row.CanceledOnUTC.Value ? $", access until {s.End.Value:yyyy-MM-dd}" : "";
                    Add(s.Row.CanceledOnUTC.Value, 2, MemberEventType.Canceled,
                        $"Canceled {s.Tier.PlanName} subscription via {s.Row.Processor}{until}", s.Row.SubscriptionId, s.Row.AmountCents);
                }
            }

            foreach (var p in payments)
            {
                var on = p.PaidOnUTC ?? p.CreatedOnUTC;
                if (!on.HasValue)
                    continue;

                switch (p.Status)
                {
                    case 2:
                        var thru = p.PaidThruUTC.HasValue ? $", paid thru {p.PaidThruUTC.Value:yyyy-MM-dd}" : "";
                        Add(on.Value, 1, MemberEventType.PaymentSucceeded, $"Payment {Money(p.TotalCents > 0 ? p.TotalCents : p.AmountCents)}{thru}", p.SubscriptionId, p.AmountCents);
                        break;
                    case 3:
                        Add(on.Value, 1, MemberEventType.PaymentFailed, $"Payment failed {Money(p.TotalCents > 0 ? p.TotalCents : p.AmountCents)}", p.SubscriptionId, p.AmountCents);
                        break;
                    case 4:
                        Add(on.Value, 1, MemberEventType.PaymentRefunded, $"Payment refunded {Money(p.TotalCents > 0 ? p.TotalCents : p.AmountCents)}", p.SubscriptionId, p.AmountCents);
                        break;
                }
            }

            return events.OrderBy(e => e.On).ThenBy(e => e.Order).Select(e => e.Event);
        }

        public static string Money(long cents) => (cents / 100.0).ToString("$#,##0.00", System.Globalization.CultureInfo.InvariantCulture);

        public static string SubscriptionStatusName(int status) => status switch
        {
            1 => "Pending",
            2 => "Active",
            3 => "Stopped",
            4 => "Paused",
            _ => "Unknown",
        };

        public static string PaymentStatusName(int status) => status switch
        {
            1 => "Pending",
            2 => "Complete",
            3 => "Failed",
            4 => "Refunded",
            _ => "Unknown",
        };
    }
}
