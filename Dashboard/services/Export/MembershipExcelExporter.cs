using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using IT.WebServices.Dashboard.Services.Helpers;
using IT.WebServices.Dashboard.Services.Membership;
using IT.WebServices.Fragments.Dashboard;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Export
{
    // Builds the membership report and member history as Excel workbooks.
    public class MembershipExcelExporter
    {
        private readonly MembershipReportService reports;

        public MembershipExcelExporter(MembershipReportService reports)
        {
            this.reports = reports;
        }

        private enum Kind { Count, Money, Rate, Growth }

        private sealed record MetricDef(
            string Label,
            Kind Kind,
            Func<MembershipPeriodMetrics, long> Count,
            Func<MembershipPeriodMetrics, double> Rate,
            Func<MembershipMetricChanges, double> Change,
            string Definition);

        private static readonly MetricDef[] METRICS =
        {
            new("Active members (end of period)", Kind.Count, m => m.ActiveAtEnd, null, c => c.ActiveAtEndPercent,
                "Members with access at the end of the period (or now, for a period still in progress)."),
            new("Active members (start of period)", Kind.Count, m => m.ActiveAtStart, null, null,
                "Members with access at the start of the period."),
            new("New subscribers", Kind.Count, m => m.NewSubscribers, null, c => c.NewSubscribersPercent,
                "Users whose first-ever membership started in the period."),
            new("Returning subscribers", Kind.Count, m => m.ReturningSubscribers, null, c => c.ReturningSubscribersPercent,
                "Previously lapsed members who started a membership again in the period (distinct users)."),
            new("Resubscriptions", Kind.Count, m => m.Resubscriptions, null, c => c.ResubscriptionsPercent,
                "Membership restarts in the period. Usually equal to returning subscribers; higher if someone returned more than once."),
            new("New subscription records", Kind.Count, m => m.NewSubscriptions, null, c => c.NewSubscriptionsPercent,
                "All subscriptions created in the period, including plan changes and processor switches by existing members."),
            new("Cancellations", Kind.Count, m => m.Cancellations, null, c => c.CancellationsPercent,
                "Subscriptions canceled in the period. The member keeps access until their paid-thru date."),
            new("Expired memberships", Kind.Count, m => m.Expirations, null, c => c.ExpirationsPercent,
                "Memberships whose access ended in the period (canceled and past paid-thru, stopped, or renewals more than 7 days overdue)."),
            new("Net membership growth", Kind.Growth, m => m.NetGrowth, null, c => c.NetGrowthChange,
                "Active at end minus active at start = new + resubscriptions - expired."),
            new("Churn rate", Kind.Rate, null, m => m.ChurnRate, c => c.ChurnRateChange,
                "Share of members active at the start who had no access at the end. Change is in percentage points."),
            new("Retention rate", Kind.Rate, null, m => m.RetentionRate, c => c.RetentionRateChange,
                "1 - churn rate. Change is in percentage points."),
            new("Monthly recurring revenue (end)", Kind.Money, m => m.MrrCentsAtEnd, null, c => c.MrrCentsAtEndPercent,
                "Monthly amount of each member's current subscription, summed over members with access at the end of the period (one subscription per member)."),
            new("Revenue collected", Kind.Money, m => m.RevenueCents, null, c => c.RevenueCentsPercent,
                "Completed subscription payments in the period (before tax)."),
        };

        // ================================================================== report workbook

        public async Task<ExportFileResponse> ExportReport(ExportMembershipReportRequest request)
        {
            request ??= new ExportMembershipReportRequest();
            var reportRequest = new GetMembershipReportRequest
            {
                Range = request.Range,
                StartUTC = request.StartUTC,
                EndUTC = request.EndUTC,
                Granularity = request.Granularity,
                PlanId = request.PlanId ?? "",
            };

            var report = await reports.BuildReport(reportRequest);
            var members = request.ExcludeMembers ? null : await reports.AllMembers(report.PlanIdFilter);
            var now = DateTime.UtcNow;

            var start = report.Summary.Current.Period.Start.ToDateTime();
            var lastDay = report.Summary.Current.Period.End.ToDateTime().AddDays(-1);
            var planName = PlanLabel(report);

            var wb = new XlsxWorkbook();
            AddSummarySheet(wb, report, start, lastDay, planName, now);
            AddTrendSheet(wb, report);
            AddTierSheet(wb, report);
            if (members != null)
                AddMembersSheet(wb, members);
            AddDefinitionsSheet(wb);

            var suffix = report.PlanIdFilter != "" ? "_" + Slug(planName) : "";
            return new ExportFileResponse
            {
                Data = ByteString.CopyFrom(wb.ToBytes()),
                FileName = $"membership-report_{start:yyyy-MM-dd}_to_{lastDay:yyyy-MM-dd}{suffix}.xlsx",
                ContentType = XlsxWorkbook.CONTENT_TYPE,
            };
        }

        private static string PlanLabel(MembershipReport report)
        {
            if (report.PlanIdFilter == "")
                return "All tiers";
            return report.Tiers.FirstOrDefault(t => t.PlanId == report.PlanIdFilter)?.PlanName ?? report.PlanIdFilter;
        }

        private static void AddSummarySheet(XlsxWorkbook wb, MembershipReport report, DateTime start, DateTime lastDay, string planName, DateTime now)
        {
            var sheet = wb.AddSheet("Summary");
            sheet.SetWidths(34, 16, 16, 12, 16, 18, 12, 16, 18, 12);

            sheet.AddRow(XlsxCell.Text("Membership report", XlsxStyle.Title));
            sheet.AddRow(XlsxCell.Text(
                $"Period {start:yyyy-MM-dd} to {lastDay:yyyy-MM-dd} (UTC), compared with the {(lastDay - start).TotalDays + 1:0} days before  |  {planName}  |  Generated {now:yyyy-MM-dd HH:mm} UTC",
                XlsxStyle.Note));
            sheet.AddRow(XlsxCell.Text(
                "Week-to-date and month-to-date compare with last week / last month up to the same point. Changes on rates are in percentage points.",
                XlsxStyle.Note));
            sheet.AddBlankRow();
            sheet.AddRow(
                XlsxCell.Text("Metric", XlsxStyle.Header),
                XlsxCell.Text("This period", XlsxStyle.Header),
                XlsxCell.Text("Previous period", XlsxStyle.Header),
                XlsxCell.Text("Change", XlsxStyle.Header),
                XlsxCell.Text("This week to date", XlsxStyle.Header),
                XlsxCell.Text("Last week (same point)", XlsxStyle.Header),
                XlsxCell.Text("WoW", XlsxStyle.Header),
                XlsxCell.Text("This month to date", XlsxStyle.Header),
                XlsxCell.Text("Last month (same point)", XlsxStyle.Header),
                XlsxCell.Text("MoM", XlsxStyle.Header));
            sheet.FrozenRows = sheet.Rows.Count;

            foreach (var def in METRICS)
            {
                var cells = new List<XlsxCell> { XlsxCell.Text(def.Label, XlsxStyle.Bold) };
                foreach (var cmp in new[] { report.Summary, report.WeekOverWeek, report.MonthOverMonth })
                {
                    cells.Add(Value(def, cmp.Current));
                    cells.Add(Value(def, cmp.Previous));
                    cells.Add(ChangeCell(def, cmp));
                }
                sheet.AddRow(cells.ToArray());
            }
        }

        private static XlsxCell Value(MetricDef def, MembershipPeriodMetrics m) => def.Kind switch
        {
            Kind.Money => XlsxCell.Cents(def.Count(m)),
            Kind.Rate => XlsxCell.Ratio(def.Rate(m)),
            _ => XlsxCell.Int(def.Count(m)),
        };

        private static XlsxCell ChangeCell(MetricDef def, MembershipComparison cmp)
        {
            if (def.Change == null)
                return XlsxCell.PercentChange(CalculationHelper.CalcPercentageChange(def.Count(cmp.Current), def.Count(cmp.Previous)));

            var change = def.Change(cmp.Change);
            return def.Kind switch
            {
                Kind.Growth => XlsxCell.IntChange((long)change),
                Kind.Rate => XlsxCell.RatioChange(change),
                _ => XlsxCell.PercentChange(change),
            };
        }

        private static void AddTrendSheet(XlsxWorkbook wb, MembershipReport report)
        {
            var unit = report.Granularity switch
            {
                SeriesGranularity.Week => "WoW",
                SeriesGranularity.Month => "MoM",
                _ => "DoD",
            };

            var sheet = wb.AddSheet(report.Granularity switch
            {
                SeriesGranularity.Week => "Weekly trend",
                SeriesGranularity.Month => "Monthly trend",
                _ => "Daily trend",
            });
            sheet.SetWidths(12, 12, 9, 11, 11, 11, 11, 11, 11, 11, 11, 11, 10, 10, 14, 14, 11, 11, 11, 11, 11, 11);
            sheet.AddHeader(
                "Period start", "Period end", "To date", "Active (start)", "Active (end)", "New subscribers",
                "Returning subscribers", "Resubscriptions", "New subscription records", "Cancellations", "Expired",
                "Net growth", "Churn rate", "Retention rate", "MRR (end)", "Revenue",
                $"Active {unit}", $"New {unit}", $"Returning {unit}", $"Expired {unit}", $"Net growth {unit}", $"Churn {unit} (pts)");

            foreach (var p in report.Points)
            {
                var m = p.Metrics;
                var c = p.ChangeFromPrevious;
                sheet.AddRow(
                    XlsxCell.OnDate(m.Period.Start.ToDateTime()),
                    XlsxCell.OnDate(m.Period.End.ToDateTime().AddDays(-1)),
                    m.IsPartial ? "Yes" : "",
                    XlsxCell.Int(m.ActiveAtStart),
                    XlsxCell.Int(m.ActiveAtEnd),
                    XlsxCell.Int(m.NewSubscribers),
                    XlsxCell.Int(m.ReturningSubscribers),
                    XlsxCell.Int(m.Resubscriptions),
                    XlsxCell.Int(m.NewSubscriptions),
                    XlsxCell.Int(m.Cancellations),
                    XlsxCell.Int(m.Expirations),
                    XlsxCell.IntChange(m.NetGrowth),
                    XlsxCell.Ratio(m.ChurnRate),
                    XlsxCell.Ratio(m.RetentionRate),
                    XlsxCell.Cents(m.MrrCentsAtEnd),
                    XlsxCell.Cents(m.RevenueCents),
                    XlsxCell.PercentChange(c.ActiveAtEndPercent),
                    XlsxCell.PercentChange(c.NewSubscribersPercent),
                    XlsxCell.PercentChange(c.ReturningSubscribersPercent),
                    XlsxCell.PercentChange(c.ExpirationsPercent),
                    XlsxCell.IntChange(c.NetGrowthChange),
                    XlsxCell.RatioChange(c.ChurnRateChange));
            }
        }

        private static void AddTierSheet(XlsxWorkbook wb, MembershipReport report)
        {
            var sheet = wb.AddSheet("By tier");
            sheet.SetWidths(22, 12, 11, 11, 11, 11, 11, 11, 11, 10, 10, 14, 14);
            sheet.AddHeader(
                "Tier", "Tier price", "Active (start)", "Active (end)", "Share of active", "New subscribers",
                "Returning subscribers", "Expired", "Net growth", "Churn rate", "Retention rate", "MRR (end)", "Revenue");

            foreach (var t in report.Tiers)
            {
                var m = t.Metrics;
                sheet.AddRow(
                    t.PlanName,
                    t.TierAmountCents > 0 ? XlsxCell.Cents(t.TierAmountCents) : XlsxCell.Blank,
                    XlsxCell.Int(m.ActiveAtStart),
                    XlsxCell.Int(m.ActiveAtEnd),
                    XlsxCell.Ratio(t.ShareOfActiveAtEnd),
                    XlsxCell.Int(m.NewSubscribers),
                    XlsxCell.Int(m.ReturningSubscribers),
                    XlsxCell.Int(m.Expirations),
                    XlsxCell.IntChange(m.NetGrowth),
                    XlsxCell.Ratio(m.ChurnRate),
                    XlsxCell.Ratio(m.RetentionRate),
                    XlsxCell.Cents(m.MrrCentsAtEnd),
                    XlsxCell.Cents(m.RevenueCents));
            }

            sheet.AddBlankRow();
            sheet.AddRow(XlsxCell.Text(
                "Members count in the tier they held at the time. Moving between tiers counts as leaving one tier and joining another here, but not in the overall totals.",
                XlsxStyle.Note));
        }

        private static void AddMembersSheet(XlsxWorkbook wb, List<MemberSummary> members)
        {
            var sheet = wb.AddSheet("Members");
            sheet.SetWidths(38, 20, 22, 30, 11, 18, 12, 12, 12, 12, 10, 10, 12, 12, 10);
            sheet.AddHeader(
                "User ID", "User name", "Display name", "Email", "Status", "Tier", "Current amount",
                "First subscribed", "Member since", "Access ends", "Times subscribed", "Tenure (days)",
                "Total paid", "Last payment", "Subscriptions");

            foreach (var m in members)
                sheet.AddRow(
                    m.UserID,
                    m.UserName,
                    m.DisplayName,
                    m.Email,
                    StatusName(m.Status),
                    m.PlanName,
                    XlsxCell.Cents(m.CurrentAmountCents),
                    XlsxCell.OnDate(D(m.FirstSubscribedOnUTC)),
                    XlsxCell.OnDate(D(m.MemberSinceUTC)),
                    XlsxCell.OnDate(D(m.AccessEndsOnUTC)),
                    XlsxCell.Int(m.TimesSubscribed),
                    XlsxCell.Int(m.TenureDays),
                    XlsxCell.Cents(m.TotalPaidCents),
                    XlsxCell.OnDate(D(m.LastPaymentOnUTC)),
                    XlsxCell.Int(m.SubscriptionCount));
        }

        private static void AddDefinitionsSheet(XlsxWorkbook wb)
        {
            var sheet = wb.AddSheet("Definitions");
            sheet.SetWidths(34, 110);
            sheet.AddHeader("Metric", "Definition");
            sheet.AddRow(XlsxCell.Text("Membership", XlsxStyle.Bold),
                "A continuous period in which a user holds at least one subscription with access (processor or manual/comped). Subscriptions that overlap, or restart within 1 day, are one membership.");
            foreach (var def in METRICS)
                sheet.AddRow(XlsxCell.Text(def.Label, XlsxStyle.Bold), def.Definition);
            sheet.AddRow(XlsxCell.Text("Status: Active", XlsxStyle.Bold), "Has access and nothing scheduled to end it.");
            sheet.AddRow(XlsxCell.Text("Status: Canceling", XlsxStyle.Bold), "Has access but has canceled; it lapses on the access-ends date.");
            sheet.AddRow(XlsxCell.Text("Status: Lapsed", XlsxStyle.Bold), "Was a member, currently has no access.");
            sheet.AddRow(XlsxCell.Text("Tier", XlsxStyle.Bold), "The highest configured subscription tier whose price the subscription amount meets; amounts below every tier are 'Other'.");
        }

        // ================================================================== member workbook

        public async Task<ExportFileResponse> ExportMember(string userId)
        {
            var history = await reports.GetMemberHistory(userId);
            if (history == null)
                return null;

            var m = history.Member;
            var wb = new XlsxWorkbook();

            var info = wb.AddSheet("Member");
            info.SetWidths(24, 60);
            info.AddRow(XlsxCell.Text($"Member history: {(m.DisplayName != "" ? m.DisplayName : m.UserName)}", XlsxStyle.Title));
            info.AddRow(XlsxCell.Text($"Generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC", XlsxStyle.Note));
            info.AddBlankRow();
            void Field(string label, XlsxCell value) => info.AddRow(XlsxCell.Text(label, XlsxStyle.Bold), value);
            Field("User ID", m.UserID);
            Field("User name", m.UserName);
            Field("Display name", m.DisplayName);
            Field("Email", m.Email);
            Field("Status", StatusName(m.Status));
            Field("Tier", m.PlanName);
            Field("Current amount", XlsxCell.Cents(m.CurrentAmountCents));
            Field("First subscribed", XlsxCell.OnDate(D(m.FirstSubscribedOnUTC)));
            Field("Member since", XlsxCell.OnDate(D(m.MemberSinceUTC)));
            Field("Access ends", XlsxCell.OnDate(D(m.AccessEndsOnUTC)));
            Field("Times subscribed", XlsxCell.Int(m.TimesSubscribed));
            Field("Tenure (days)", XlsxCell.Int(m.TenureDays));
            Field("Total paid", XlsxCell.Cents(m.TotalPaidCents));
            Field("Last payment", XlsxCell.OnDate(D(m.LastPaymentOnUTC)));

            var spells = wb.AddSheet("Memberships");
            spells.SetWidths(8, 18, 18, 9, 10, 20, 20);
            spells.AddHeader("#", "Start (UTC)", "End (UTC)", "Ongoing", "Days", "Started on tier", "Ended on tier");
            foreach (var s in history.Memberships)
                spells.AddRow(XlsxCell.Int(s.Number), XlsxCell.OnDateTime(D(s.StartUTC)), XlsxCell.OnDateTime(D(s.EndUTC)),
                    s.Ongoing ? "Yes" : "", XlsxCell.Int(s.DurationDays), s.StartPlanName, s.EndPlanName);

            var subs = wb.AddSheet("Subscriptions");
            subs.SetWidths(38, 10, 28, 10, 12, 18, 18, 18, 18, 18, 11, 12);
            subs.AddHeader("Subscription ID", "Processor", "Processor subscription ID", "Status", "Amount", "Tier",
                "Created (UTC)", "Canceled (UTC)", "Paid thru (UTC)", "Access ends (UTC)", "Counts", "Total paid");
            foreach (var s in history.Subscriptions)
                subs.AddRow(s.SubscriptionID, s.Processor, s.ProcessorSubscriptionID, s.Status, XlsxCell.Cents(s.AmountCents), s.PlanName,
                    XlsxCell.OnDateTime(D(s.CreatedOnUTC)), XlsxCell.OnDateTime(D(s.CanceledOnUTC)), XlsxCell.OnDateTime(D(s.PaidThruUTC)),
                    XlsxCell.OnDateTime(D(s.AccessEndsOnUTC)), s.CountsAsMembership ? "Yes" : "No (never paid)", XlsxCell.Cents(s.TotalPaidCents));

            var payments = wb.AddSheet("Payments");
            payments.SetWidths(38, 38, 10, 12, 10, 12, 18, 18, 18);
            payments.AddHeader("Payment ID", "Subscription ID", "Status", "Amount", "Tax", "Total", "Created (UTC)", "Paid (UTC)", "Paid thru (UTC)");
            foreach (var p in history.Payments)
                payments.AddRow(p.PaymentID, p.SubscriptionID, p.Status, XlsxCell.Cents(p.AmountCents), XlsxCell.Cents(p.TaxCents),
                    XlsxCell.Cents(p.TotalCents), XlsxCell.OnDateTime(D(p.CreatedOnUTC)), XlsxCell.OnDateTime(D(p.PaidOnUTC)), XlsxCell.OnDateTime(D(p.PaidThruUTC)));

            var timeline = wb.AddSheet("Timeline");
            timeline.SetWidths(18, 18, 70, 38, 12);
            timeline.AddHeader("When (UTC)", "Event", "Details", "Subscription ID", "Amount");
            foreach (var e in history.Events)
                timeline.AddRow(XlsxCell.OnDateTime(D(e.OnUTC)), EventName(e.Type), e.Description, e.SubscriptionID,
                    e.AmountCents != 0 ? XlsxCell.Cents(e.AmountCents) : XlsxCell.Blank);

            var who = m.UserName != "" ? m.UserName : m.UserID;
            return new ExportFileResponse
            {
                Data = ByteString.CopyFrom(wb.ToBytes()),
                FileName = $"member-history_{Slug(who)}_{DateTime.UtcNow:yyyy-MM-dd}.xlsx",
                ContentType = XlsxWorkbook.CONTENT_TYPE,
            };
        }

        // ================================================================== helpers

        private static DateTime? D(Timestamp ts) => ts?.ToDateTime();

        public static string StatusName(MembershipStatus status) => status switch
        {
            MembershipStatus.Active => "Active",
            MembershipStatus.Canceling => "Canceling",
            MembershipStatus.Lapsed => "Lapsed",
            _ => "Never active",
        };

        private static string EventName(MemberEventType type) => type switch
        {
            MemberEventType.Joined => "Joined",
            MemberEventType.Resubscribed => "Resubscribed",
            MemberEventType.PlanChanged => "Subscription started",
            MemberEventType.Canceled => "Canceled",
            MemberEventType.Expired => "Expired",
            MemberEventType.PaymentSucceeded => "Payment",
            MemberEventType.PaymentFailed => "Payment failed",
            MemberEventType.PaymentRefunded => "Refund",
            _ => "",
        };

        private static string Slug(string value)
        {
            var sb = new StringBuilder();
            foreach (var ch in value ?? "")
                sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? char.ToLowerInvariant(ch) : '-');
            var slug = sb.ToString().Trim('-');
            if (slug.Length > 60) slug = slug.Substring(0, 60);
            return slug == "" ? "export" : slug;
        }
    }
}
