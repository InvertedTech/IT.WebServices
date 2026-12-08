using IT.WebServices.Fragments.Comment;
using IT.WebServices.Fragments.Content;
using IT.WebServices.Mcp;
using IT.WebServices.Mcp.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class DIExtensions
    {
        public static IServiceCollection AddMcpClasses(this IServiceCollection services)
        {
            services.AddSingleton(new McpRateLimiter(TimeProvider.System));
            services.AddScoped<McpSettings>();

            services.AddGrpcClient<ContentInterface.ContentInterfaceClient>();
            services.AddGrpcClient<CommentInterface.CommentInterfaceClient>();
            services.AddGrpcClient<AssetInterface.AssetInterfaceClient>();

            services
                .AddMcpServer()
                .WithHttpTransport()
                // Applies [Authorize] on tools: tools/list leaves out tools the user's roles
                // can't use, and tools/call refuses them. Uses the app's AddAuthorization().
                .AddAuthorizationFilters()
                .WithTools<CMSTools>()
                .WithTools<CommentTools>()
                .WithTools<AssetTools>();

            return services;
        }

        public static IApplicationBuilder UseMcpGate(this IApplicationBuilder app)
        {
            return app.UseWhen(
                ctx => ctx.Request.Path.StartsWithSegments("/mcp"),
                branch => branch.UseMiddleware<McpGateMiddleware>());
        }

        public static void MapMcpServices(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapMcp("/mcp").RequireAuthorization();
        }
    }
}
