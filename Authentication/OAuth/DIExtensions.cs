using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Services;
using Microsoft.AspNetCore.Builder;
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

            return services;
        }

        public static void MapOAuthServices(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGrpcService<OAuthService>();
        }
    }
}
