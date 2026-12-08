using IT.WebServices.Dashboard.Services;
using IT.WebServices.Dashboard.Services.Data;
using IT.WebServices.Dashboard.Services.Export;
using IT.WebServices.Dashboard.Services.Membership;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IT.WebServices.Helpers;
using System;
using System.Collections.Generic;
using System.Text;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class DependencyInjectionExtensions
    {
        public static IServiceCollection AddDashboardClasses(this IServiceCollection services)
        {
            services.AddSingleton<IUserDataProvider, SqlUserDataProvider>();
            services.AddSingleton<ISubscriptionDataProvider, SqlSubscriptionDataProvider>();
            services.AddSingleton<IContentKpiDataProvider, SqlContentKpiDataProvider>();
            services.AddSingleton<IMembershipDataProvider, SqlMembershipDataProvider>();
            services.AddSingleton<MembershipReportService>();
            services.AddSingleton<MembershipExcelExporter>();
            services.TryAddSingleton<MySQLHelper>();
            services.TryAddSingleton<SettingsHelper>();
            return services;
        }

        public static void MapDashboardGrpcServices(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGrpcService<DashboardService>();
        }
    }
}
