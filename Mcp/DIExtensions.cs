using IT.WebServices.Authentication;
using IT.WebServices.Fragments.Comment;
using IT.WebServices.Fragments.Content;
using IT.WebServices.Helpers;
using IT.WebServices.Mcp;
using IT.WebServices.Mcp.Tools;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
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
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, McpMetadata.AddChallenge);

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
            // Only content and comment staff can use MCP at all; each tool then checks its own role.
            endpoints.MapGet(McpMetadata.ProtectedResourcePath, McpMetadata.ProtectedResource).AllowAnonymous().RequireCors(PublicCors.PolicyName);
            endpoints.MapGet(McpMetadata.ProtectedResourcePath + "/mcp", McpMetadata.ProtectedResource).AllowAnonymous().RequireCors(PublicCors.PolicyName);

            endpoints.MapMcp("/mcp").RequireAuthorization(new AuthorizeAttribute
            {
                Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT + "," + RoleAbilities.ROLE_CAN_MODERATE_COMMENT
            });
        }
    }
}
