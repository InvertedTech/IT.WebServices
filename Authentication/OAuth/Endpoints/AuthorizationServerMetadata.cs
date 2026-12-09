using IT.WebServices.Helpers;
using IT.WebServices.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using System.Collections.Generic;

namespace IT.WebServices.Authentication.OAuth.Endpoints
{
    public static class AuthorizationServerMetadata
    {
        public const string Path = "/.well-known/oauth-authorization-server";

        public static IResult Get(HttpRequest request, IOptions<AppSettings> settings)
        {
            var baseUrl = PublicUrl.GetBaseUrl(request, settings.Value);

            return Results.Json(new Dictionary<string, object>
            {
                ["issuer"] = baseUrl,
                ["authorization_endpoint"] = baseUrl + "/oauth/authorize",
                ["token_endpoint"] = baseUrl + "/oauth/token",
                ["registration_endpoint"] = baseUrl + "/oauth/register",
                ["response_types_supported"] = new[] { "code" },
                ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
                ["code_challenge_methods_supported"] = new[] { "S256" },
                ["token_endpoint_auth_methods_supported"] = new[] { "none" },
                ["client_id_metadata_document_supported"] = true,
            });
        }
    }
}
