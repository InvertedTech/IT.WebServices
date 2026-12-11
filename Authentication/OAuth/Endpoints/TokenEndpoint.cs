using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Authentication.Services.Helpers;
using IT.WebServices.Helpers;
using IT.WebServices.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Endpoints
{
    public static class TokenEndpoint
    {
        public const string Path = "/oauth/token";

        private static readonly Regex CodeVerifierPattern = new("^[A-Za-z0-9\\-._~]{43,128}$", RegexOptions.Compiled);
        private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);
        private const int AccessTokenLifetimeSeconds = 7 * 24 * 60 * 60;

        public static async Task<IResult> Post(
            HttpRequest request,
            RedirectUriPolicy redirectPolicy,
            IOAuthCodeDataProvider codeProvider,
            IOAuthRefreshTokenDataProvider refreshTokenProvider,
            IOAuthClientDataProvider clientProvider,
            AgentUserPolicy userPolicy,
            TokenHelper tokenHelper,
            OAuthRateLimiter rateLimiter,
            OAuthAudit audit,
            IOptions<AppSettings> settings,
            ILoggerFactory loggerFactory)
        {
            request.HttpContext.Response.Headers.CacheControl = "no-store";
            request.HttpContext.Response.Headers.Pragma = "no-cache";

            if (!await redirectPolicy.IsMcpEnabled())
                return Error("temporarily_unavailable", "MCP is turned off.", StatusCodes.Status503ServiceUnavailable);

            var ip = request.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!rateLimiter.TryAcquire("token:" + ip, 60, TimeSpan.FromMinutes(1)))
                return Error("slow_down", "Too many token requests. Try again shortly.", StatusCodes.Status429TooManyRequests);

            if (!request.HasFormContentType)
                return Error("invalid_request", "The body must be application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync();
            var grantType = form["grant_type"].ToString();
            var clientId = form["client_id"].ToString();
            var resource = form["resource"].ToString();

            if (string.IsNullOrEmpty(clientId))
                return Error("invalid_request", "client_id is required.");

            var mcpResource = PublicUrl.GetBaseUrl(request, settings.Value) + "/mcp";
            if (!string.IsNullOrEmpty(resource) && !string.Equals(resource.TrimEnd('/'), mcpResource, StringComparison.Ordinal))
                return Error("invalid_target", "Tokens can only be issued for this site's MCP endpoint.");

            var logger = loggerFactory.CreateLogger("IT.WebServices.Authentication.OAuth.TokenEndpoint");

            return grantType switch
            {
                "authorization_code" => await ExchangeCode(form, clientId, codeProvider, refreshTokenProvider, clientProvider, userPolicy, tokenHelper, audit, logger),
                "refresh_token" => await Refresh(form, clientId, refreshTokenProvider, clientProvider, userPolicy, tokenHelper, audit, logger),
                _ => Error("unsupported_grant_type", "Only authorization_code and refresh_token are supported."),
            };
        }

        private static async Task<IResult> ExchangeCode(
            IFormCollection form,
            string clientId,
            IOAuthCodeDataProvider codeProvider,
            IOAuthRefreshTokenDataProvider refreshTokenProvider,
            IOAuthClientDataProvider clientProvider,
            AgentUserPolicy userPolicy,
            TokenHelper tokenHelper,
            OAuthAudit audit,
            ILogger logger)
        {
            var code = form["code"].ToString();
            var redirectUri = form["redirect_uri"].ToString();
            var codeVerifier = form["code_verifier"].ToString();

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(redirectUri) || string.IsNullOrEmpty(codeVerifier))
                return Error("invalid_request", "code, redirect_uri and code_verifier are required.");

            var stored = await codeProvider.Take(code);
            if (stored == null || stored.ExpiresOnUTC <= DateTime.UtcNow)
                return Error("invalid_grant", "The authorization code is invalid or has expired.");

            if (!string.Equals(stored.ClientID, clientId, StringComparison.Ordinal))
                return Error("invalid_grant", "The authorization code was issued to a different client.");

            if (!string.Equals(stored.RedirectUri, redirectUri, StringComparison.Ordinal))
                return Error("invalid_grant", "redirect_uri does not match the authorization request.");

            if (!CodeVerifierPattern.IsMatch(codeVerifier) || !VerifyPkce(codeVerifier, stored.CodeChallenge))
                return Error("invalid_grant", "The code_verifier does not match the code_challenge.");

            var user = await userPolicy.GetAllowedUser(stored.UserID);
            if (user == null)
                return Error("invalid_grant", "This account can't connect AI agents.");

            var connectionId = Guid.NewGuid();

            var accessToken = await tokenHelper.GenerateToken(stored.UserID, AgentTokenClaims.Create(connectionId, stored.ClientID));
            if (string.IsNullOrEmpty(accessToken))
                return Error("server_error", "Could not issue a token.", StatusCodes.Status500InternalServerError);

            var now = DateTime.UtcNow;
            var refreshToken = NewSecret();

            await refreshTokenProvider.Save(refreshToken, new StoredRefreshToken()
            {
                ConnectionID = connectionId,
                ClientID = stored.ClientID,
                UserID = stored.UserID,
                ConnectedOnUTC = now,
                ExpiresOnUTC = now.Add(RefreshTokenLifetime),
                LastUsedOnUTC = now,
            });

            await clientProvider.MarkUsed(stored.ClientID);
            await audit.TokenIssued(user, stored.ClientID, connectionId, "authorization_code");

            logger.LogInformation("OAuth access token issued to client {ClientId} for user {UserId}", stored.ClientID, stored.UserID);

            return Success(accessToken, refreshToken);
        }

        private static async Task<IResult> Refresh(
            IFormCollection form,
            string clientId,
            IOAuthRefreshTokenDataProvider refreshTokenProvider,
            IOAuthClientDataProvider clientProvider,
            AgentUserPolicy userPolicy,
            TokenHelper tokenHelper,
            OAuthAudit audit,
            ILogger logger)
        {
            var refreshToken = form["refresh_token"].ToString();
            if (string.IsNullOrEmpty(refreshToken))
                return Error("invalid_request", "refresh_token is required.");

            var stored = await refreshTokenProvider.Take(refreshToken);
            if (stored == null || stored.ExpiresOnUTC <= DateTime.UtcNow)
                return Error("invalid_grant", "The refresh token is invalid or has expired.");

            if (!string.Equals(stored.ClientID, clientId, StringComparison.Ordinal))
                return Error("invalid_grant", "The refresh token was issued to a different client.");

            var user = await userPolicy.GetAllowedUser(stored.UserID);
            if (user == null)
                return Error("invalid_grant", "This account can't connect AI agents.");

            var accessToken = await tokenHelper.GenerateToken(stored.UserID, AgentTokenClaims.Create(stored.ConnectionID, stored.ClientID));
            if (string.IsNullOrEmpty(accessToken))
                return Error("server_error", "Could not issue a token.", StatusCodes.Status500InternalServerError);

            var now = DateTime.UtcNow;
            var newRefreshToken = NewSecret();

            await refreshTokenProvider.Save(newRefreshToken, new StoredRefreshToken()
            {
                ConnectionID = stored.ConnectionID,
                ClientID = stored.ClientID,
                UserID = stored.UserID,
                ConnectedOnUTC = stored.ConnectedOnUTC,
                ExpiresOnUTC = now.Add(RefreshTokenLifetime),
                LastUsedOnUTC = now,
            });

            await clientProvider.MarkUsed(stored.ClientID);
            await audit.TokenIssued(user, stored.ClientID, stored.ConnectionID, "refresh_token");

            logger.LogInformation("OAuth access token refreshed for client {ClientId} and user {UserId}", stored.ClientID, stored.UserID);

            return Success(accessToken, newRefreshToken);
        }

        private static bool VerifyPkce(string codeVerifier, string codeChallenge)
        {
            var computed = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(computed), Encoding.ASCII.GetBytes(codeChallenge));
        }

        private static string NewSecret()
        {
            return WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        }

        private static IResult Success(string accessToken, string refreshToken)
        {
            return Results.Json(new Dictionary<string, object>
            {
                ["access_token"] = accessToken,
                ["token_type"] = "Bearer",
                ["expires_in"] = AccessTokenLifetimeSeconds,
                ["refresh_token"] = refreshToken,
            });
        }

        private static IResult Error(string error, string description, int statusCode = StatusCodes.Status400BadRequest)
        {
            return Results.Json(new Dictionary<string, string>
            {
                ["error"] = error,
                ["error_description"] = description,
            }, statusCode: statusCode);
        }
    }
}
