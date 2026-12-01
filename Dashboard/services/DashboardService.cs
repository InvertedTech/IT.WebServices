using Grpc.Core;
using IT.WebServices.Authentication;
using IT.WebServices.Dashboard.Services.Data;
using IT.WebServices.Dashboard.Services.Export;
using IT.WebServices.Dashboard.Services.Membership;
using IT.WebServices.Fragments.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services
{
    [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE_OR_BOT)]
    public class DashboardService : DashboardInterface.DashboardInterfaceBase
    {
        private readonly ILogger<DashboardService> logger;
        private readonly IUserDataProvider users;
        private readonly ISubscriptionDataProvider subs;
        private readonly IContentKpiDataProvider content;
        private readonly MembershipReportService membership;
        private readonly MembershipExcelExporter exporter;

        public DashboardService(
            ILogger<DashboardService> logger,
            IUserDataProvider users,
            ISubscriptionDataProvider subs,
            IContentKpiDataProvider content,
            MembershipReportService membership,
            MembershipExcelExporter exporter)
        {
            this.logger = logger;
            this.users = users;
            this.subs = subs;
            this.content = content;
            this.membership = membership;
            this.exporter = exporter;
        }

        public override Task<GetMembershipReportResponse> GetMembershipReport(GetMembershipReportRequest request, ServerCallContext context)
            => Run("membership report", async () => new GetMembershipReportResponse
            {
                Report = await membership.BuildReport(request),
                AsOfUTC = Timestamp.FromDateTime(DateTime.UtcNow),
            });

        // Member-level data includes personal details, so bots are not allowed
        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE)]
        public override Task<ListMembersResponse> ListMembers(ListMembersRequest request, ServerCallContext context)
            => Run("member list", () => membership.ListMembers(request));

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE)]
        public override Task<GetMemberHistoryResponse> GetMemberHistory(GetMemberHistoryRequest request, ServerCallContext context)
            => Run("member history", async () => await membership.GetMemberHistory(request?.UserID)
                ?? throw new RpcException(new Status(StatusCode.NotFound, "No subscriptions found for that user")));

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE)]
        public override Task<ExportFileResponse> ExportMembershipReport(ExportMembershipReportRequest request, ServerCallContext context)
            => Run("membership export", () => exporter.ExportReport(request));

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER_OR_SERVICE)]
        public override Task<ExportFileResponse> ExportMemberHistory(ExportMemberHistoryRequest request, ServerCallContext context)
            => Run("member history export", async () => await exporter.ExportMember(request?.UserID)
                ?? throw new RpcException(new Status(StatusCode.NotFound, "No subscriptions found for that user")));

        private async Task<T> Run<T>(string what, Func<Task<T>> action)
        {
            try
            {
                return await action();
            }
            catch (RpcException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error building {What}", what);
                throw new RpcException(new Status(StatusCode.Internal, $"Unable to load {what}"));
            }
        }

        public override async Task<GetKpisResponse> GetKpis(GetKpisRequest request, ServerCallContext context)
        {
            var usersTask = GetUserKpis();
            var subscriptionsTask = GetSubscriptionKpis();
            var contentTask = content.GetContentKpis();

            await Task.WhenAll(usersTask, subscriptionsTask, contentTask);

            return new GetKpisResponse
            {
                Users = await usersTask,
                Subscriptions = await subscriptionsTask,
                Content = await contentTask,
                AsOfUTC = Timestamp.FromDateTime(DateTime.UtcNow),
            };
        }

        public override async Task<GetPaidSubscriptionsResponse> GetPaidSubscriptions(GetPaidSubscriptionsRequest request, ServerCallContext context)
        {
            var report = await subs.GetPaidSubscriptions(request?.Range ?? DashboardRange.Unspecified);
            if (report == null)
                throw new RpcException(new Status(StatusCode.Internal, "Unable to load paid subscriptions report"));

            return new GetPaidSubscriptionsResponse
            {
                Report = report,
                AsOfUTC = Timestamp.FromDateTime(DateTime.UtcNow),
            };
        }

        private  async Task<UserKpis> GetUserKpis()
        {
            return await users.GetUserKpis();
        }

        private async Task<SubscriptionKpis> GetSubscriptionKpis()
        {
            return await subs.GetSubscriptionKpis();
        }
    }
}
