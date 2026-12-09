using Microsoft.AspNetCore.Routing;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class OAuthDIExtensions
    {
        public static IServiceCollection AddOAuthClasses(this IServiceCollection services)
        {
            return services;
        }

        public static void MapOAuthServices(this IEndpointRouteBuilder endpoints)
        {
        }
    }
}
