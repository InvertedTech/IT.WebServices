using IT.WebServices.Authentication;
using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Endpoints;
using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Authentication.OAuth.Services;
using IT.WebServices.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class OAuthDIExtensions
    {
        public static IServiceCollection AddOAuthClasses(this IServiceCollection services)
        {
            services.AddSingleton<IOAuthClientDataProvider, SqlOAuthClientDataProvider>();
            services.AddSingleton<IOAuthCodeDataProvider, SqlOAuthCodeDataProvider>();
            services.AddSingleton<IOAuthRefreshTokenDataProvider, SqlOAuthRefreshTokenDataProvider>();

            services.AddSingleton<RedirectUriPolicy>();
            services.AddSingleton<OAuthClientResolver>();
            services.AddSingleton<OAuthRateLimiter>();
            services.AddSingleton<AgentUserPolicy>();
            services.AddSingleton<PendingAuthorizationStore>();
            services.AddSingleton<AgentConnectionValidator>();
            services.AddSingleton<OAuthAudit>();
            services.AddSingleton<IAgentConnectionValidator>(sp => sp.GetRequiredService<AgentConnectionValidator>());

            services.AddCors(PublicCors.Configure);

            return services;
        }

        public static void MapOAuthServices(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGrpcService<OAuthService>();
            endpoints.MapGet(AuthorizationServerMetadata.Path, AuthorizationServerMetadata.Get).AllowAnonymous().RequireCors(PublicCors.PolicyName);
            endpoints.MapPost(RegisterEndpoint.Path, RegisterEndpoint.Post).AllowAnonymous().RequireCors(PublicCors.PolicyName);
            endpoints.MapPost(TokenEndpoint.Path, TokenEndpoint.Post).AllowAnonymous().RequireCors(PublicCors.PolicyName);
        }
    }
}
