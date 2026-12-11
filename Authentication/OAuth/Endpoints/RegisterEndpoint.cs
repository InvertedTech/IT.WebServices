using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Helpers;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Endpoints
{
    public static class RegisterEndpoint
    {
        public const string Path = "/oauth/register";

        private static readonly string[] SupportedGrantTypes = { "authorization_code", "refresh_token" };

        public static async Task<IResult> Post(HttpRequest request, RedirectUriPolicy policy, IOAuthClientDataProvider clientProvider, OAuthRateLimiter rateLimiter, OAuthAudit audit)
        {
            if (!await policy.IsMcpEnabled())
                return Error("temporarily_unavailable", "MCP is turned off.", StatusCodes.Status503ServiceUnavailable);

            var ip = request.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!rateLimiter.TryAcquire("register:" + ip, 30, TimeSpan.FromHours(1)))
                return Error("too_many_requests", "Too many registrations. Try again later.", StatusCodes.Status429TooManyRequests);

            RegistrationRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync<RegistrationRequest>();
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
            {
                return Error("invalid_client_metadata", "The body must be a JSON object.");
            }

            if (body?.RedirectUris == null || body.RedirectUris.Count == 0)
                return Error("invalid_redirect_uri", "At least one redirect URI is required.");

            if (body.RedirectUris.Count > 10 || body.RedirectUris.Any(u => string.IsNullOrWhiteSpace(u) || u.Length > 2000))
                return Error("invalid_redirect_uri", "Too many redirect URIs, or one is empty or too long.");

            foreach (var uri in body.RedirectUris)
            {
                if (!await policy.IsAllowed(uri))
                    return Error("invalid_redirect_uri", $"The redirect URI {uri} is not allowed.");
            }

            if (body.TokenEndpointAuthMethod != null && body.TokenEndpointAuthMethod != "none")
                return Error("invalid_client_metadata", "Only public clients are supported. Use token_endpoint_auth_method none.");

            if (body.GrantTypes != null && body.GrantTypes.Any(g => !SupportedGrantTypes.Contains(g)))
                return Error("invalid_client_metadata", "Only the authorization_code and refresh_token grants are supported.");

            if (body.ResponseTypes != null && body.ResponseTypes.Any(r => r != "code"))
                return Error("invalid_client_metadata", "Only the code response type is supported.");

            var name = string.IsNullOrWhiteSpace(body.ClientName) ? "Unnamed client" : body.ClientName.Trim();

            var client = new StoredOAuthClient()
            {
                ClientID = Guid.NewGuid().ToString(),
                ClientName = name.Length > 200 ? name[..200] : name,
                RedirectUris = body.RedirectUris.Distinct().ToList(),
                CreatedOnUTC = DateTime.UtcNow,
            };

            await clientProvider.Save(client);

            if (await clientProvider.GetById(client.ClientID) == null)
                return Error("server_error", "The client could not be saved.", StatusCodes.Status500InternalServerError);

            await audit.ClientRegistered(client.ClientID, client.ClientName, "dynamic_registration", client.RedirectUris, ip);

            return Results.Json(new Dictionary<string, object>
            {
                ["client_id"] = client.ClientID,
                ["client_id_issued_at"] = new DateTimeOffset(client.CreatedOnUTC).ToUnixTimeSeconds(),
                ["client_name"] = client.ClientName,
                ["redirect_uris"] = client.RedirectUris,
                ["grant_types"] = SupportedGrantTypes,
                ["response_types"] = new[] { "code" },
                ["token_endpoint_auth_method"] = "none",
            }, statusCode: StatusCodes.Status201Created);
        }

        private static IResult Error(string error, string description, int statusCode = StatusCodes.Status400BadRequest)
        {
            return Results.Json(new Dictionary<string, string>
            {
                ["error"] = error,
                ["error_description"] = description,
            }, statusCode: statusCode);
        }

        private class RegistrationRequest
        {
            [JsonPropertyName("redirect_uris")]
            public List<string>? RedirectUris { get; set; }

            [JsonPropertyName("client_name")]
            public string? ClientName { get; set; }

            [JsonPropertyName("token_endpoint_auth_method")]
            public string? TokenEndpointAuthMethod { get; set; }

            [JsonPropertyName("grant_types")]
            public List<string>? GrantTypes { get; set; }

            [JsonPropertyName("response_types")]
            public List<string>? ResponseTypes { get; set; }
        }
    }
}
