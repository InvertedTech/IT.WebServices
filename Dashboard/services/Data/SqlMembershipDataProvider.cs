using IT.WebServices.Dashboard.Services.Helpers;
using IT.WebServices.Dashboard.Services.Membership;
using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Data
{
    internal class SqlMembershipDataProvider : IMembershipDataProvider
    {
        private static readonly TimeSpan CACHE_FOR = TimeSpan.FromMinutes(2);

        private readonly MySQLHelper sql;
        private readonly SettingsHelper settings;
        private readonly ILogger log;
        private readonly SemaphoreSlim gate = new(1, 1);
        private MembershipLedger cached;

        public SqlMembershipDataProvider(MySQLHelper sql, SettingsHelper settings, ILogger<SqlMembershipDataProvider> log)
        {
            this.sql = sql;
            this.settings = settings;
            this.log = log;
        }

        public async Task<MembershipLedger> GetLedger()
        {
            var current = cached;
            if (current != null && DateTime.UtcNow - current.BuiltAtUTC < CACHE_FOR)
                return current;

            await gate.WaitAsync();
            try
            {
                current = cached;
                if (current != null && DateTime.UtcNow - current.BuiltAtUTC < CACHE_FOR)
                    return current;

                var now = DateTime.UtcNow;
                var subs = await LoadSubscriptions();
                subs.AddRange(await LoadManualSubscriptions());
                var users = await LoadUsers();
                var revenue = await LoadDailyRevenue();

                cached = MembershipLedger.Build(subs, users, revenue, TierResolver.FromSettings(settings), now);
                log.LogInformation("Membership ledger built: {Subs} subscriptions, {Members} members in {Ms} ms",
                    subs.Count, cached.MemberList.Count, (DateTime.UtcNow - now).TotalMilliseconds);
                return cached;
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<long> GetRevenueCents(MembershipLedger ledger, DateTime start, DateTime end, string planId)
        {
            var fromCache = ledger.DailyRevenueCents(start, end, planId);
            if (fromCache.HasValue)
                return fromCache.Value;

            const string query = @"
                SELECT
                    CAST(COALESCE(AmountCents, 0) AS SIGNED) AS amount_cents,
                    CAST(COALESCE(SUM(AmountCents), 0) AS SIGNED) AS revenue_cents
                FROM Payment_Generic_Payment
                WHERE Status = 2
                    AND PaidOnUTC >= @start
                    AND PaidOnUTC < @end
                GROUP BY amount_cents
            ";

            var filter = !string.IsNullOrEmpty(planId);
            long total = 0;
            await using var reader = await sql.ReturnReader(query,
                new MySqlParameter("start", start),
                new MySqlParameter("end", end));
            while (await reader.ReadAsync())
            {
                if (!filter || ledger.Tiers.Resolve(reader.GetInt64(0)).PlanId == planId)
                    total += reader.GetInt64(1);
            }
            return total;
        }

        public async Task<List<PaymentRow>> GetPaymentsForUser(string userId, IEnumerable<string> subscriptionIds)
        {
            var parameters = new List<MySqlParameter> { new MySqlParameter("userId", userId) };
            var subFilter = "";
            var ids = (subscriptionIds ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            if (ids.Count > 0)
            {
                var names = new List<string>();
                for (var i = 0; i < ids.Count; i++)
                {
                    names.Add("@sub" + i);
                    parameters.Add(new MySqlParameter("sub" + i, ids[i]));
                }
                subFilter = " OR InternalSubscriptionID IN (" + string.Join(", ", names) + ")";
            }

            var query = @"
                SELECT
                    InternalPaymentID,
                    InternalSubscriptionID,
                    CAST(COALESCE(Status, 0) AS SIGNED),
                    CAST(COALESCE(AmountCents, 0) AS SIGNED),
                    CAST(COALESCE(TaxCents, 0) AS SIGNED),
                    CAST(COALESCE(TotalCents, 0) AS SIGNED),
                    CreatedOnUTC,
                    PaidOnUTC,
                    PaidThruUTC
                FROM Payment_Generic_Payment
                WHERE UserID = @userId" + subFilter + @"
                ORDER BY COALESCE(PaidOnUTC, CreatedOnUTC)
            ";

            var list = new List<PaymentRow>();
            await using var reader = await sql.ReturnReader(query, parameters.ToArray());
            while (await reader.ReadAsync())
            {
                list.Add(new PaymentRow
                {
                    PaymentId = Str(reader, 0),
                    SubscriptionId = Str(reader, 1),
                    Status = (int)reader.GetInt64(2),
                    AmountCents = reader.GetInt64(3),
                    TaxCents = reader.GetInt64(4),
                    TotalCents = reader.GetInt64(5),
                    CreatedOnUTC = Date(reader, 6),
                    PaidOnUTC = Date(reader, 7),
                    PaidThruUTC = Date(reader, 8),
                });
            }
            return list;
        }

        private async Task<List<SubscriptionRow>> LoadSubscriptions()
        {
            const string query = @"
                SELECT
                    s.InternalSubscriptionID,
                    s.UserID,
                    s.ProcessorName,
                    s.ProcessorSubscriptionID,
                    CAST(COALESCE(s.Status, 0) AS SIGNED),
                    CAST(COALESCE(s.AmountCents, 0) AS SIGNED),
                    s.CreatedOnUTC,
                    s.CanceledOnUTC,
                    s.ModifiedOnUTC,
                    p.LastPaidThruUTC,
                    p.LastPaidOnUTC,
                    CAST(COALESCE(p.PaidCents, 0) AS SIGNED),
                    CAST(COALESCE(p.PaymentCount, 0) AS SIGNED)
                FROM Payment_Generic_Subscription s
                LEFT JOIN (
                    SELECT
                        InternalSubscriptionID,
                        MAX(PaidThruUTC) AS LastPaidThruUTC,
                        MAX(PaidOnUTC) AS LastPaidOnUTC,
                        SUM(AmountCents) AS PaidCents,
                        COUNT(*) AS PaymentCount
                    FROM Payment_Generic_Payment
                    WHERE Status = 2
                    GROUP BY InternalSubscriptionID
                ) p ON p.InternalSubscriptionID = s.InternalSubscriptionID
                WHERE s.UserID IS NOT NULL
                    AND s.CreatedOnUTC IS NOT NULL
            ";

            var list = new List<SubscriptionRow>();
            await using var reader = await sql.ReturnReader(query);
            while (await reader.ReadAsync())
            {
                list.Add(new SubscriptionRow
                {
                    SubscriptionId = Str(reader, 0),
                    UserId = Str(reader, 1),
                    Processor = Str(reader, 2),
                    ProcessorSubscriptionId = Str(reader, 3),
                    Status = (int)reader.GetInt64(4),
                    AmountCents = reader.GetInt64(5),
                    CreatedOnUTC = Date(reader, 6).Value,
                    CanceledOnUTC = Date(reader, 7),
                    ModifiedOnUTC = Date(reader, 8),
                    LastPaidThruUTC = Date(reader, 9),
                    LastPaidOnUTC = Date(reader, 10),
                    PaidCents = reader.GetInt64(11),
                    PaymentCount = (int)reader.GetInt64(12),
                });
            }
            return list;
        }

        private async Task<List<SubscriptionRow>> LoadManualSubscriptions()
        {
            const string query = @"
                SELECT
                    ManualSubscriptionID,
                    UserID,
                    CAST(COALESCE(AmountCents, 0) AS SIGNED),
                    CreatedOnUTC,
                    CanceledOnUTC,
                    ModifiedOnUTC
                FROM Payment_Manual_Subscription
                WHERE UserID IS NOT NULL
                    AND CreatedOnUTC IS NOT NULL
            ";

            var list = new List<SubscriptionRow>();
            await using var reader = await sql.ReturnReader(query);
            while (await reader.ReadAsync())
            {
                var canceled = Date(reader, 4);
                list.Add(new SubscriptionRow
                {
                    SubscriptionId = Str(reader, 0),
                    UserId = Str(reader, 1),
                    Processor = "manual",
                    ProcessorSubscriptionId = "",
                    Status = canceled.HasValue ? 3 : 2,
                    AmountCents = reader.GetInt64(2),
                    CreatedOnUTC = Date(reader, 3).Value,
                    CanceledOnUTC = canceled,
                    ModifiedOnUTC = Date(reader, 5),
                });
            }
            return list;
        }

        private async Task<List<UserRow>> LoadUsers()
        {
            const string query = @"
                SELECT u.UserID, u.UserName, u.DisplayName, u.Email
                FROM Auth_User u
                INNER JOIN (
                    SELECT UserID FROM Payment_Generic_Subscription WHERE UserID IS NOT NULL
                    UNION
                    SELECT UserID FROM Payment_Manual_Subscription WHERE UserID IS NOT NULL
                ) s ON s.UserID = u.UserID
            ";

            var list = new List<UserRow>();
            await using var reader = await sql.ReturnReader(query);
            while (await reader.ReadAsync())
            {
                list.Add(new UserRow
                {
                    UserId = Str(reader, 0),
                    UserName = Str(reader, 1),
                    DisplayName = Str(reader, 2),
                    Email = Str(reader, 3),
                });
            }
            return list;
        }

        private async Task<List<DailyRevenueRow>> LoadDailyRevenue()
        {
            const string query = @"
                SELECT
                    DATE_FORMAT(PaidOnUTC, '%Y-%m-%d') AS day,
                    CAST(COALESCE(AmountCents, 0) AS SIGNED) AS amount_cents,
                    CAST(COALESCE(SUM(AmountCents), 0) AS SIGNED) AS revenue_cents
                FROM Payment_Generic_Payment
                WHERE Status = 2
                    AND PaidOnUTC IS NOT NULL
                GROUP BY day, amount_cents
            ";

            var list = new List<DailyRevenueRow>();
            await using var reader = await sql.ReturnReader(query);
            while (await reader.ReadAsync())
            {
                var day = DateTime.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                list.Add(new DailyRevenueRow
                {
                    Day = DateTime.SpecifyKind(day, DateTimeKind.Utc),
                    AmountCents = reader.GetInt64(1),
                    RevenueCents = reader.GetInt64(2),
                });
            }
            return list;
        }

        private static string Str(DbDataReader r, int i) => r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);

        private static DateTime? Date(DbDataReader r, int i)
            => r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);
    }
}
