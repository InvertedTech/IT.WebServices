using IT.WebServices.Content.CMS.Services.Data;
using IT.WebServices.Dashboard.Services.Helpers;
using IT.WebServices.Fragments.Dashboard;
using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Data
{
    // Content KPIs, using the same windows as the user/subscription KPIs:
    //   current  = start of this month  -> now
    //   previous = start of last month  -> same moment last month
    internal class SqlContentKpiDataProvider : IContentKpiDataProvider
    {
        // A user "completed" a piece of content once their progress (0..1) reaches this.
        // Progress is a FLOAT column, so compare against a hair below 0.9 to catch 0.9f.
        private const double COMPLETED_PROGRESS = 0.9 - 0.0001;
        private const int TOP_LIKED_DAYS = 30;
        private const int TOP_LIKED_COUNT = 5;
        private static readonly string ANONYMOUS_USER_ID = Guid.Empty.ToString();

        private readonly MySQLHelper sql;
        private readonly IAssetDataProvider assets;
        private readonly ILogger log;

        public SqlContentKpiDataProvider(MySQLHelper sql, IAssetDataProvider assets, ILogger<SqlContentKpiDataProvider> log)
        {
            this.sql = sql;
            this.assets = assets;
            this.log = log;
        }

        public async Task<ContentKpis> GetContentKpis()
        {
            try
            {
                var now = DateTime.UtcNow;
                var curStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var curEnd = now;
                var prevStart = curStart.AddMonths(-1);
                var prevEnd = now.AddMonths(-1);

                var viewersCur = await GetUniqueViewers(curStart, curEnd);
                var viewersPrev = await GetUniqueViewers(prevStart, prevEnd);

                var completionCur = await GetCompletionRate(curStart, curEnd);
                var completionPrev = await GetCompletionRate(prevStart, prevEnd);

                var medianCur = await GetMedianProgress(curStart, curEnd);
                var medianPrev = await GetMedianProgress(prevStart, prevEnd);

                var assetLengths = new Dictionary<string, uint>();
                var consumptionCur = await GetAvgConsumptionSeconds(curStart, curEnd, assetLengths);
                var consumptionPrev = await GetAvgConsumptionSeconds(prevStart, prevEnd, assetLengths);

                var kpis = new ContentKpis
                {
                    UniqueViewers = new CountComparison
                    {
                        CurrentCount = viewersCur,
                        PreviousCount = viewersPrev,
                        PercentageChange = CalculationHelper.CalcPercentageChange(viewersCur, viewersPrev),
                    },
                    CompletionRate = Ratio(completionCur, completionPrev),
                    MedianCompletionPercent = Ratio(medianCur, medianPrev),
                    AvgConsumptionSeconds = Ratio(consumptionCur, consumptionPrev),
                };

                kpis.TopLikedContent.AddRange(await GetTopLikedContent(now.AddDays(-TOP_LIKED_DAYS)));

                return kpis;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error loading content KPIs");
                return null;
            }
        }

        private static RatioComparison Ratio(double current, double previous) => new RatioComparison
        {
            CurrentRatio = current,
            PreviousRatio = previous,
            PercentageChange = CalculationHelper.CalcPercentageChange(current, previous),
        };

        private static MySqlParameter[] Window(DateTime start, DateTime end) => new[]
        {
            new MySqlParameter("start", start),
            new MySqlParameter("end", end),
        };

        // Distinct signed-in users who viewed anything in the window (anonymous views are logged as Guid.Empty)
        private async Task<long> GetUniqueViewers(DateTime start, DateTime end)
        {
            const string query = @"
                SELECT CAST(COUNT(DISTINCT UserID) AS SIGNED)
                FROM Stats_Views
                WHERE ViewedOnUTC >= @start
                    AND ViewedOnUTC < @end
                    AND UserID <> @anon
            ";

            var p = new List<MySqlParameter>(Window(start, end)) { new MySqlParameter("anon", ANONYMOUS_USER_ID) };
            await using var reader = await sql.ReturnReader(query, p.ToArray());
            return await reader.ReadAsync() ? reader.GetInt64(0) : 0;
        }

        // Share of user/content progress records touched in the window that reached COMPLETED_PROGRESS (0..1)
        private async Task<double> GetCompletionRate(DateTime start, DateTime end)
        {
            const string query = @"
                SELECT
                    CAST(COUNT(*) AS SIGNED) AS started,
                    CAST(COALESCE(SUM(CASE WHEN Progress >= @completed THEN 1 ELSE 0 END), 0) AS SIGNED) AS completed
                FROM Stats_ContentUser
                WHERE Progress IS NOT NULL
                    AND ProgressUpdatedOnUTC >= @start
                    AND ProgressUpdatedOnUTC < @end
            ";

            var p = new List<MySqlParameter>(Window(start, end)) { new MySqlParameter("completed", COMPLETED_PROGRESS) };
            await using var reader = await sql.ReturnReader(query, p.ToArray());
            if (!await reader.ReadAsync())
                return 0;

            var started = reader.GetInt64(0);
            var completed = reader.GetInt64(1);
            return started > 0 ? (double)completed / started : 0;
        }

        // Median progress (0..1) across user/content progress records touched in the window
        private async Task<double> GetMedianProgress(DateTime start, DateTime end)
        {
            const string query = @"
                SELECT COALESCE(AVG(t.Progress), 0)
                FROM (
                    SELECT
                        Progress,
                        ROW_NUMBER() OVER (ORDER BY Progress) AS rn,
                        COUNT(*) OVER () AS cnt
                    FROM Stats_ContentUser
                    WHERE Progress IS NOT NULL
                        AND ProgressUpdatedOnUTC >= @start
                        AND ProgressUpdatedOnUTC < @end
                ) t
                WHERE t.rn IN (FLOOR((t.cnt + 1) / 2), CEIL((t.cnt + 1) / 2))
            ";

            await using var reader = await sql.ReturnReader(query, Window(start, end));
            if (!await reader.ReadAsync() || reader.IsDBNull(0))
                return 0;

            return Convert.ToDouble(reader.GetValue(0));
        }

        // Average seconds consumed per user/content record = progress x media length.
        // Only audio content has a known length (asset LengthSeconds); Rumble/YouTube video and
        // written content have no duration recorded, so they are excluded from this average.
        private async Task<double> GetAvgConsumptionSeconds(DateTime start, DateTime end, Dictionary<string, uint> lengthCache)
        {
            const string query = @"
                SELECT
                    c.AudioAssetID,
                    CAST(COUNT(*) AS SIGNED) AS records,
                    COALESCE(SUM(cu.Progress), 0) AS progress_sum
                FROM Stats_ContentUser cu
                INNER JOIN CMS_Content c ON c.ContentID = cu.ContentID
                WHERE cu.Progress IS NOT NULL
                    AND cu.ProgressUpdatedOnUTC >= @start
                    AND cu.ProgressUpdatedOnUTC < @end
                    AND c.AudioAssetID IS NOT NULL
                    AND c.AudioAssetID <> ''
                GROUP BY c.AudioAssetID
            ";

            var rows = new List<(string AssetId, long Records, double ProgressSum)>();
            await using (var reader = await sql.ReturnReader(query, Window(start, end)))
            {
                while (await reader.ReadAsync())
                    rows.Add((reader.GetString(0), reader.GetInt64(1), Convert.ToDouble(reader.GetValue(2))));
            }

            double totalSeconds = 0;
            long totalRecords = 0;
            foreach (var row in rows)
            {
                var length = await GetAudioLengthSeconds(row.AssetId, lengthCache);
                if (length == 0)
                    continue;

                totalSeconds += row.ProgressSum * length;
                totalRecords += row.Records;
            }

            return totalRecords > 0 ? totalSeconds / totalRecords : 0;
        }

        private async Task<uint> GetAudioLengthSeconds(string assetId, Dictionary<string, uint> cache)
        {
            if (cache.TryGetValue(assetId, out var cached))
                return cached;

            uint length = 0;
            if (Guid.TryParse(assetId, out var id))
            {
                try
                {
                    var asset = await assets.GetById(id);
                    length = asset?.Audio?.Public?.Data?.LengthSeconds ?? 0;
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Unable to load audio asset {AssetId} for consumption KPI", assetId);
                }
            }

            cache[assetId] = length;
            return length;
        }

        // Most-liked content by likes given since `since` (unlikes clear LikedOnUTC, so these are live likes)
        private async Task<List<TopLikedContentItem>> GetTopLikedContent(DateTime since)
        {
            var query = $@"
                SELECT
                    cu.ContentID,
                    COALESCE(c.Title, '') AS title,
                    CAST(COUNT(*) AS SIGNED) AS likes
                FROM Stats_ContentUser cu
                LEFT JOIN CMS_Content c ON c.ContentID = cu.ContentID
                WHERE cu.LikedOnUTC IS NOT NULL
                    AND cu.LikedOnUTC >= @since
                    AND c.DeletedOnUTC IS NULL
                GROUP BY cu.ContentID, c.Title
                ORDER BY likes DESC, cu.ContentID
                LIMIT {TOP_LIKED_COUNT}
            ";

            var items = new List<TopLikedContentItem>();
            await using var reader = await sql.ReturnReader(query, new MySqlParameter("since", since));
            while (await reader.ReadAsync())
            {
                items.Add(new TopLikedContentItem
                {
                    ContentId = reader.GetString(0),
                    ContentTitle = reader.GetString(1),
                    LikeCount = reader.GetInt64(2),
                });
            }

            return items;
        }
    }
}
