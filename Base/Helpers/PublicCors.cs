using Microsoft.AspNetCore.Cors.Infrastructure;

namespace IT.WebServices.Helpers
{
    public static class PublicCors
    {
        public const string PolicyName = "PublicOAuth";

        public static void Configure(CorsOptions options)
        {
            options.AddPolicy(PolicyName, policy => policy
                .AllowAnyOrigin()
                .AllowAnyHeader()
                .WithMethods("GET", "POST")
                .WithExposedHeaders("WWW-Authenticate"));
        }
    }
}
