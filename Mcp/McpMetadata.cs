using IT.WebServices.Helpers;
using IT.WebServices.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Mcp
{
    public static class McpMetadata
    {
        public const string ProtectedResourcePath = "/.well-known/oauth-protected-resource";

        public static IResult ProtectedResource(HttpRequest request, IOptions<AppSettings> settings)
        {
            var baseUrl = PublicUrl.GetBaseUrl(request, settings.Value);

            return Results.Json(new Dictionary<string, object>
            {
                ["resource"] = baseUrl + "/mcp",
                ["authorization_servers"] = new[] { baseUrl },
                ["bearer_methods_supported"] = new[] { "header" },
            });
        }

        public static void AddChallenge(JwtBearerOptions options)
        {
            options.Events ??= new JwtBearerEvents();

            var previous = options.Events.OnChallenge;

            options.Events.OnChallenge = async context =>
            {
                if (!context.Request.Path.StartsWithSegments("/mcp"))
                {
                    await previous(context);
                    return;
                }

                context.HandleResponse();

                var settings = context.HttpContext.RequestServices.GetRequiredService<IOptions<AppSettings>>().Value;
                var baseUrl = PublicUrl.GetBaseUrl(context.Request, settings);

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{baseUrl}{ProtectedResourcePath}/mcp\"";
            };
        }
    }
}
