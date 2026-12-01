using Google.Protobuf.WellKnownTypes;
using IT.WebServices.Authentication;
using IT.WebServices.Dashboard.Services.Export;
using IT.WebServices.Fragments.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Controllers
{
    // Direct .xlsx downloads for the admin dashboard (a plain link/fetch instead of base64 over gRPC).
    //   GET /api/admin/dashboard/export/membership.xlsx?range=30d|3m|6m|1y|all&start=2026-01-01&end=2026-03-31&granularity=day|week|month&planId=500&excludeMembers=false
    //   GET /api/admin/dashboard/export/members/{userId}.xlsx
    [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE)]
    [Route("/api/admin/dashboard/export")]
    [ApiController]
    public class DashboardExportController : Controller
    {
        private readonly ILogger logger;
        private readonly MembershipExcelExporter exporter;

        public DashboardExportController(ILogger<DashboardExportController> logger, MembershipExcelExporter exporter)
        {
            this.logger = logger;
            this.exporter = exporter;
        }

        [HttpGet("membership.xlsx")]
        public async Task<IActionResult> MembershipReport(
            [FromQuery] string range = null,
            [FromQuery] DateTime? start = null,
            [FromQuery] DateTime? end = null,
            [FromQuery] string granularity = null,
            [FromQuery] string planId = null,
            [FromQuery] bool excludeMembers = false)
        {
            var request = new ExportMembershipReportRequest
            {
                Range = ParseRange(range),
                Granularity = ParseGranularity(granularity),
                PlanId = planId ?? "",
                ExcludeMembers = excludeMembers,
            };
            if (start.HasValue) request.StartUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(start.Value.Date, DateTimeKind.Utc));
            if (end.HasValue) request.EndUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(end.Value.Date, DateTimeKind.Utc));

            try
            {
                var file = await exporter.ExportReport(request);
                return File(file.Data.ToByteArray(), file.ContentType, file.FileName);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error exporting membership report");
                return StatusCode(500);
            }
        }

        [HttpGet("members/{userId}.xlsx")]
        public async Task<IActionResult> MemberHistory(string userId)
        {
            try
            {
                var file = await exporter.ExportMember(userId);
                if (file == null)
                    return NotFound();
                return File(file.Data.ToByteArray(), file.ContentType, file.FileName);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error exporting member history for {UserId}", userId);
                return StatusCode(500);
            }
        }

        private static DashboardRange ParseRange(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant().Replace("dashboard_range_", "").Replace("_", "").Replace("-", ""))
            {
                case "3m": case "last3months": case "2": return DashboardRange.Last3Months;
                case "6m": case "last6months": case "3": return DashboardRange.Last6Months;
                case "1y": case "12m": case "last1year": case "4": return DashboardRange.Last1Year;
                case "all": case "alltime": case "5": return DashboardRange.AllTime;
                default: return DashboardRange.Last30Days;
            }
        }

        private static SeriesGranularity ParseGranularity(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant().Replace("series_granularity_", ""))
            {
                case "day": case "daily": case "1": return SeriesGranularity.Day;
                case "week": case "weekly": case "2": return SeriesGranularity.Week;
                case "month": case "monthly": case "3": return SeriesGranularity.Month;
                default: return SeriesGranularity.Unspecified;
            }
        }
    }
}
