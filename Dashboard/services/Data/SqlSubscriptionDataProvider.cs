using IT.WebServices.Fragments.Dashboard;
using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;          // ← NEW (for DateTime.ParseExact)
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Google.Protobuf.WellKnownTypes; // ← NEW (for Timestamp)
using IT.WebServices.Dashboard.Services.Helpers;
using MySql.Data.MySqlClient;

namespace IT.WebServices.Dashboard.Services.Data
{
    internal class SqlSubscriptionDataProvider : ISubscriptionDataProvider
    {
        public readonly MySQLHelper sql;
        private readonly SettingsHelper settings;
        private readonly ILogger log;

        public SqlSubscriptionDataProvider(MySQLHelper sql, SettingsHelper settings, ILogger<SqlSubscriptionDataProvider> log)
        {
            this.sql = sql;
            this.settings = settings;
            this.log = log;
        }

        public async Task<SubscriptionKpis> GetSubscriptionKpis()
        {
            try
            {
                // ==================== 1. Current vs Previous month KPIs ====================
                const string query = @"
                    SELECT
                        CAST(COALESCE(SUM(CASE WHEN Status = 2 THEN 1 ELSE 0 END), 0) AS SIGNED) AS active_subs_current,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC >= DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01') THEN 1 ELSE 0 END), 0) AS SIGNED) AS new_subs_current,
                        CAST(COALESCE(SUM(CASE WHEN CanceledOnUTC IS NOT NULL AND CanceledOnUTC >= DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01') THEN 1 ELSE 0 END), 0) AS SIGNED) AS canceled_subs_current,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC >= DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01') THEN AmountCents ELSE 0 END), 0) AS SIGNED) AS new_revenue_current,
                        CAST(COALESCE(SUM(CASE WHEN Status = 2 THEN AmountCents ELSE 0 END), 0) AS SIGNED) AS total_revenue_current,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC < DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01') AND (Status = 2 OR CanceledOnUTC >= DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01')) THEN 1 ELSE 0 END), 0) AS SIGNED) AS active_subs_previous,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC >= DATE_FORMAT(DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH), '%Y-%m-01') AND CreatedOnUTC < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH) THEN 1 ELSE 0 END), 0) AS SIGNED) AS new_subs_previous,
                        CAST(COALESCE(SUM(CASE WHEN CanceledOnUTC >= DATE_FORMAT(DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH), '%Y-%m-01') AND CanceledOnUTC < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH) THEN 1 ELSE 0 END), 0) AS SIGNED) AS canceled_subs_previous,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC >= DATE_FORMAT(DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH), '%Y-%m-01') AND CreatedOnUTC < DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 MONTH) THEN AmountCents ELSE 0 END), 0) AS SIGNED) AS new_revenue_previous,
                        CAST(COALESCE(SUM(CASE WHEN CreatedOnUTC < DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01') AND (Status = 2 OR CanceledOnUTC >= DATE_FORMAT(UTC_TIMESTAMP(), '%Y-%m-01')) THEN AmountCents ELSE 0 END), 0) AS SIGNED) AS total_revenue_previous
                    FROM Payment_Generic_Subscription
                ";

                await using var reader = await sql.ReturnReader(query);

                var kpis = new SubscriptionKpis();

                if (await reader.ReadAsync())
                {
                    var activeSubsCurrent = reader.GetInt64(0);
                    var newSubsCurrent = reader.GetInt64(1);
                    var canceledSubsCurrent = reader.GetInt64(2);
                    var newRevenueCurrent = reader.GetInt64(3);
                    var totalRevenueCurrent = reader.GetInt64(4);
                    var activeSubsPrevious = reader.GetInt64(5);
                    var newSubsPrevious = reader.GetInt64(6);
                    var canceledSubsPrevious = reader.GetInt64(7);
                    var newRevenuePrevious = reader.GetInt64(8);
                    var totalRevenuePrevious = reader.GetInt64(9);

                    kpis.ActiveSubscriptions = new CountComparison
                    {
                        CurrentCount = activeSubsCurrent,
                        PreviousCount = activeSubsPrevious,
                        PercentageChange = CalculationHelper.CalcPercentageChange(activeSubsCurrent, activeSubsPrevious),
                    };

                    kpis.NewSubscriptions = new CountComparison
                    {
                        CurrentCount = newSubsCurrent,
                        PreviousCount = newSubsPrevious,
                        PercentageChange = CalculationHelper.CalcPercentageChange(newSubsCurrent, newSubsPrevious),
                    };

                    kpis.CanceledSubscriptions = new CountComparison
                    {
                        CurrentCount = canceledSubsCurrent,
                        PreviousCount = canceledSubsPrevious,
                        PercentageChange = CalculationHelper.CalcPercentageChange(canceledSubsCurrent, canceledSubsPrevious),
                    };

                    kpis.NewSubscriptionRevenue = new CentsComparison
                    {
                        CurrentCents = newRevenueCurrent,
                        PreviousCents = newRevenuePrevious,
                        PercentageChange = CalculationHelper.CalcPercentageChange(newRevenueCurrent, newRevenuePrevious),
                    };

                    kpis.TotalSubscriptionRevenue = new CentsComparison
                    {
                        CurrentCents = totalRevenueCurrent,
                        PreviousCents = totalRevenuePrevious,
                        PercentageChange = CalculationHelper.CalcPercentageChange(totalRevenueCurrent, totalRevenuePrevious),
                    };
                }

                // ==================== 2. Month-over-month New + Canceled + Total Revenue Series ====================
                // Joins each month bucket to every subscription active at any point during that month
                // (created before bucket end, not canceled before bucket start), so revenue_value is the
                // month's recurring revenue, while new/canceled count the events inside the bucket.
                // PERF: a long-lived subscription joins to up to 13 buckets (~13x fan-out, unindexed).
                // If GetKpis gets slow, replace with per-bucket aggregates or a monthly rollup table.
                const string seriesQuery = @"
                    SELECT
                        ds.bucket_start,
                        COUNT(CASE WHEN DATE_FORMAT(s.CreatedOnUTC, '%Y-%m-01') = ds.bucket_start THEN 1 END) AS new_value,
                        COUNT(CASE WHEN DATE_FORMAT(s.CanceledOnUTC, '%Y-%m-01') = ds.bucket_start THEN 1 END) AS canceled_value,
                        CAST(COALESCE(SUM(COALESCE(s.AmountCents, 0)), 0) AS SIGNED) AS revenue_value
                    FROM (
                        SELECT
                            DATE_FORMAT(
                                DATE_ADD(
                                    DATE_FORMAT(DATE_SUB(UTC_TIMESTAMP(), INTERVAL 12 MONTH), '%Y-%m-01'),
                                    INTERVAL t.n MONTH
                                ),
                                '%Y-%m-01'
                            ) AS bucket_start
                        FROM (
                            SELECT 0 AS n UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3
                            UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7
                            UNION ALL SELECT 8 UNION ALL SELECT 9 UNION ALL SELECT 10
                            UNION ALL SELECT 11 UNION ALL SELECT 12
                        ) t
                    ) ds
                    LEFT JOIN Payment_Generic_Subscription s
                        ON s.CreatedOnUTC < DATE_ADD(ds.bucket_start, INTERVAL 1 MONTH)
                        AND (s.CanceledOnUTC IS NULL OR s.CanceledOnUTC >= ds.bucket_start)
                    GROUP BY ds.bucket_start
                    ORDER BY ds.bucket_start ASC
                ";

                await using var seriesReader = await sql.ReturnReader(seriesQuery);

                var newSeriesList = new List<CountSeriesPoint>();
                var canceledSeriesList = new List<CountSeriesPoint>();
                var revenueSeriesList = new List<CentsSeriesPoint>();

                while (await seriesReader.ReadAsync())
                {
                    var bucketStartStr = seriesReader.GetString(0);
                    var newValue = seriesReader.GetInt64(1);
                    var canceledValue = seriesReader.GetInt64(2);
                    var revenueValue = seriesReader.GetInt64(3);

                    // Convert MySQL YYYY-MM-01 string to protobuf Timestamp (UTC)
                    var bucketStartDt = DateTime.ParseExact(bucketStartStr, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var bucketStartTs = Timestamp.FromDateTime(DateTime.SpecifyKind(bucketStartDt, DateTimeKind.Utc));

                    // BucketEnd = first day of next month (exclusive end of bucket)
                    var nextMonthDt = bucketStartDt.AddMonths(1);
                    var bucketEndTs = Timestamp.FromDateTime(DateTime.SpecifyKind(nextMonthDt, DateTimeKind.Utc));

                    // New Subscriptions series
                    newSeriesList.Add(new CountSeriesPoint
                    {
                        BucketStart = bucketStartTs,
                        BucketEnd = bucketEndTs,
                        Value = newValue
                    });

                    // Canceled Subscriptions series
                    canceledSeriesList.Add(new CountSeriesPoint
                    {
                        BucketStart = bucketStartTs,
                        BucketEnd = bucketEndTs,
                        Value = canceledValue
                    });

                    // Total Revenue series (using AmountCents column)
                    revenueSeriesList.Add(new CentsSeriesPoint
                    {
                        BucketStart = bucketStartTs,
                        BucketEnd = bucketEndTs,
                        ValueCents = revenueValue
                    });
                }

                kpis.NewSubscriptionsSeries.AddRange(newSeriesList);
                kpis.CanceledSubscriptionsSeries.AddRange(canceledSeriesList);
                kpis.TotalRevenueSeries.AddRange(revenueSeriesList);

                // ==================== 3. Top plans by revenue ====================
                kpis.TopPlansByRevenue.AddRange(await GetTopPlansByRevenue());

                return kpis;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error loading subscription KPIs");
                return null;
            }
        }

        // Recurring revenue of active subscriptions grouped by subscription tier, so the plans add up to
        // TotalSubscriptionRevenue.CurrentCents. A subscription belongs to the highest tier whose price it
        // meets (same rule as SubscriptionLevel); anything below the cheapest tier is grouped as "Other".
        private async Task<List<TopPlanByRevenue>> GetTopPlansByRevenue()
        {
            const string query = @"
                SELECT
                    CAST(COALESCE(AmountCents, 0) AS SIGNED) AS amount_cents,
                    CAST(COALESCE(SUM(AmountCents), 0) AS SIGNED) AS revenue_cents
                FROM Payment_Generic_Subscription
                WHERE Status = 2
                GROUP BY amount_cents
            ";

            var tiers = TierResolver.FromSettings(settings);

            var byPlan = new Dictionary<string, TopPlanByRevenue>();

            await using (var reader = await sql.ReturnReader(query))
            {
                while (await reader.ReadAsync())
                {
                    var amountCents = reader.GetInt64(0);
                    var revenueCents = reader.GetInt64(1);

                    var tier = tiers.Resolve(amountCents);
                    var planId = tier.PlanId;
                    var planName = tier.PlanName;

                    if (!byPlan.TryGetValue(planId, out var plan))
                    {
                        plan = new TopPlanByRevenue { PlanId = planId, PlanName = planName };
                        byPlan[planId] = plan;
                    }

                    plan.RevenueCents += revenueCents;
                }
            }

            return byPlan.Values
                .Where(p => p.RevenueCents > 0)
                .OrderByDescending(p => p.RevenueCents)
                .ToList();
        }

        public async Task<PaidSubscriptionsReport> GetPaidSubscriptions(DashboardRange range)
        {
            try
            {
                if (range == DashboardRange.Unspecified)
                    range = DashboardRange.Last30Days;

                var today = DateTime.UtcNow.Date;
                DateTime start;
                int bucketCount;
                SeriesGranularity granularity;
                string bucketFormat; // fixed SQL fragment, never user input

                switch (range)
                {
                    case DashboardRange.Last3Months:
                        // 13 Monday-start weeks, including the current week
                        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                        start = weekStart.AddDays(-7 * 12);
                        bucketCount = 13;
                        granularity = SeriesGranularity.Week;
                        bucketFormat = "DATE_FORMAT(DATE_SUB(DATE(PaidOnUTC), INTERVAL WEEKDAY(PaidOnUTC) DAY), '%Y-%m-%d')";
                        break;
                    case DashboardRange.Last6Months:
                        start = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
                        bucketCount = 6;
                        granularity = SeriesGranularity.Month;
                        bucketFormat = "DATE_FORMAT(PaidOnUTC, '%Y-%m-01')";
                        break;
                    case DashboardRange.Last1Year:
                        start = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-11);
                        bucketCount = 12;
                        granularity = SeriesGranularity.Month;
                        bucketFormat = "DATE_FORMAT(PaidOnUTC, '%Y-%m-01')";
                        break;
                    case DashboardRange.Last30Days:
                    default:
                        range = DashboardRange.Last30Days;
                        start = today.AddDays(-29);
                        bucketCount = 30;
                        granularity = SeriesGranularity.Day;
                        bucketFormat = "DATE_FORMAT(PaidOnUTC, '%Y-%m-%d')";
                        break;
                }

                start = DateTime.SpecifyKind(start, DateTimeKind.Utc);
                DateTime BucketEnd(DateTime s) => granularity switch
                {
                    SeriesGranularity.Week => s.AddDays(7),
                    SeriesGranularity.Month => s.AddMonths(1),
                    _ => s.AddDays(1),
                };
                // Weeks shift by 52 weeks so they stay Monday-aligned; days/months shift a calendar year
                DateTime PreviousYear(DateTime s) => granularity == SeriesGranularity.Week
                    ? s.AddDays(-364)
                    : s.AddYears(-1);

                // Build every bucket up front so empty periods show as zero
                var buckets = new List<DateTime>(bucketCount);
                var cursor = start;
                for (var i = 0; i < bucketCount; i++)
                {
                    buckets.Add(cursor);
                    cursor = BucketEnd(cursor);
                }
                var end = cursor;

                var current = await QueryPaidBuckets(bucketFormat, start, end);
                var previous = await QueryPaidBuckets(bucketFormat, PreviousYear(start), PreviousYear(end));

                var report = new PaidSubscriptionsReport
                {
                    Range = range,
                    Granularity = granularity,
                    Period = new DateRange
                    {
                        Start = Timestamp.FromDateTime(start),
                        End = Timestamp.FromDateTime(end),
                    },
                };

                foreach (var bucketStart in buckets)
                {
                    current.TryGetValue(bucketStart, out var cur);
                    report.Points.Add(new PaidSubscriptionsPoint
                    {
                        BucketStart = Timestamp.FromDateTime(bucketStart),
                        BucketEnd = Timestamp.FromDateTime(BucketEnd(bucketStart)),
                        NumSuccessfulSubs = cur.Count,
                        AmountCents = cur.Cents,
                    });
                    report.TotalSuccessfulSubs += cur.Count;
                    report.TotalAmountCents += cur.Cents;

                    var prevStart = PreviousYear(bucketStart);
                    previous.TryGetValue(prevStart, out var prev);
                    report.PreviousYearPoints.Add(new PaidSubscriptionsPoint
                    {
                        BucketStart = Timestamp.FromDateTime(prevStart),
                        BucketEnd = Timestamp.FromDateTime(BucketEnd(prevStart)),
                        NumSuccessfulSubs = prev.Count,
                        AmountCents = prev.Cents,
                    });
                    report.PreviousYearTotalSuccessfulSubs += prev.Count;
                    report.PreviousYearTotalAmountCents += prev.Cents;
                }

                return report;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error loading paid subscriptions report");
                return null;
            }
        }

        // bucketFormat must be one of the fixed SQL fragments above, never user input
        private async Task<Dictionary<DateTime, (long Count, long Cents)>> QueryPaidBuckets(string bucketFormat, DateTime start, DateTime end)
        {
            var query = $@"
                SELECT
                    {bucketFormat} AS bucket_start,
                    CAST(COUNT(*) AS SIGNED) AS num_successful_subs,
                    CAST(COALESCE(SUM(AmountCents), 0) AS SIGNED) AS amount_cents
                FROM Payment_Generic_Payment
                WHERE Status = 2
                    AND PaidOnUTC >= @start
                    AND PaidOnUTC < @end
                GROUP BY bucket_start
            ";

            var byBucket = new Dictionary<DateTime, (long Count, long Cents)>();
            await using (var reader = await sql.ReturnReader(query,
                new MySqlParameter("start", start),
                new MySqlParameter("end", end)))
            {
                while (await reader.ReadAsync())
                {
                    var key = DateTime.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    byBucket[key] = (reader.GetInt64(1), reader.GetInt64(2));
                }
            }

            return byBucket;
        }
    }
}