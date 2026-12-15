using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Authentication.OAuth.Models;
using IT.WebServices.Authentication.Services.Helpers;
using IT.WebServices.Fragments.Authentication;
using IT.WebServices.Fragments.Generic;
using IT.WebServices.Helpers;
using IT.WebServices.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Controllers
{
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Route("oauth/authorize")]
    public class OAuthController : Controller
    {
        private static readonly Regex CodeChallengePattern = new("^[A-Za-z0-9\\-._~]{43,128}$", RegexOptions.Compiled);
        private static readonly TimeSpan CodeLifetime = TimeSpan.FromSeconds(60);

        private readonly OAuthClientResolver clientResolver;
        private readonly RedirectUriPolicy redirectPolicy;
        private readonly PendingAuthorizationStore pendingStore;
        private readonly IOAuthCodeDataProvider codeProvider;
        private readonly AgentUserPolicy userPolicy;
        private readonly CredentialHelper credentialHelper;
        private readonly OAuthRateLimiter rateLimiter;
        private readonly OAuthAudit audit;
        private readonly AppSettings settings;
        private readonly ILogger<OAuthController> logger;

        public OAuthController(OAuthClientResolver clientResolver, RedirectUriPolicy redirectPolicy, PendingAuthorizationStore pendingStore, IOAuthCodeDataProvider codeProvider, AgentUserPolicy userPolicy, CredentialHelper credentialHelper, OAuthRateLimiter rateLimiter, OAuthAudit audit, IOptions<AppSettings> settings, ILogger<OAuthController> logger)
        {
            this.clientResolver = clientResolver;
            this.redirectPolicy = redirectPolicy;
            this.pendingStore = pendingStore;
            this.codeProvider = codeProvider;
            this.userPolicy = userPolicy;
            this.credentialHelper = credentialHelper;
            this.rateLimiter = rateLimiter;
            this.audit = audit;
            this.settings = settings.Value;
            this.logger = logger;
        }

        [HttpGet("")]
        public async Task<IActionResult> Authorize(
            [FromQuery(Name = "response_type")] string? responseType,
            [FromQuery(Name = "client_id")] string? clientId,
            [FromQuery(Name = "redirect_uri")] string? redirectUri,
            [FromQuery(Name = "code_challenge")] string? codeChallenge,
            [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod,
            [FromQuery(Name = "state")] string? state,
            [FromQuery(Name = "resource")] string? resource)
        {
            if (!await redirectPolicy.IsMcpEnabled())
                return ErrorPage("AI agent connections are turned off for this site.");

            var client = await clientResolver.Resolve(clientId ?? string.Empty);
            if (client == null)
                return ErrorPage("This app isn't registered with the site. Try connecting again from the app.");

            if (string.IsNullOrWhiteSpace(redirectUri)
                || !client.RedirectUris.Any(r => RedirectUriPolicy.Matches(r, redirectUri))
                || !await redirectPolicy.IsAllowed(redirectUri))
                return ErrorPage("This app asked to return to an address the site doesn't allow.");

            if (responseType != "code")
                return RedirectWithError(redirectUri, "unsupported_response_type", "Only the code response type is supported.", state);

            if (codeChallengeMethod != "S256" || string.IsNullOrEmpty(codeChallenge) || !CodeChallengePattern.IsMatch(codeChallenge))
                return RedirectWithError(redirectUri, "invalid_request", "A PKCE code_challenge with method S256 is required.", state);

            if (!string.IsNullOrEmpty(resource) && !string.Equals(resource.TrimEnd('/'), McpResource(), StringComparison.Ordinal))
                return RedirectWithError(redirectUri, "invalid_target", "Tokens can only be issued for this site's MCP endpoint.", state);

            var pending = new PendingAuthorization()
            {
                ClientId = client.ClientID,
                ClientName = client.ClientName,
                RedirectUri = redirectUri,
                CodeChallenge = codeChallenge,
                State = state,
                Resource = resource,
            };

            if (IsAzureMode())
                return StartAzureSignIn(pending);

            var signedIn = ONUserHelper.ParseUser(HttpContext);
            if (signedIn != null)
            {
                var user = await userPolicy.GetAllowedUser(signedIn.Id);
                if (user != null)
                {
                    pending.UserId = user.Normal.Public.UserID;
                    pendingStore.Save(HttpContext, pending);
                    await audit.SignedIn(user, pending.ClientId, pending.ClientName, "existing_session", ClientIp());
                    return ConsentPage(pending, user);
                }
            }

            pendingStore.Save(HttpContext, pending);
            logger.LogInformation("OAuth using local sign-in for client {ClientId} on {Instance}", pending.ClientId, Environment.MachineName);
            return SignInPage(pending);
        }

        [HttpGet("azure")]
        public async Task<IActionResult> AzureReturn([FromQuery(Name = "ticket")] string? ticket)
        {
            var pending = pendingStore.Load(HttpContext);
            if (pending == null || string.IsNullOrEmpty(pending.Nonce))
                return ErrorPage("This sign-in has expired. Start again from the app.");

            if (!IsAzureMode()
                || !OAuthHandoffTicket.TryRead(ticket, out var userId, out var nonce)
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(nonce), Encoding.UTF8.GetBytes(pending.Nonce)))
            {
                logger.LogWarning("OAuth Microsoft sign-in returned an invalid ticket for client {ClientId}", pending.ClientId);
                await audit.SignInFailed(string.Empty, pending.ClientId, pending.ClientName, "invalid_ticket", ClientIp());
                return ErrorPage("Sign-in didn't complete. Start again from the app.");
            }

            pending.Nonce = null;
            pending.AzureVerified = true;

            var user = await userPolicy.GetAllowedUser(userId);
            if (user == null)
            {
                await audit.SignInFailed(userId.ToString(), pending.ClientId, pending.ClientName, "not_allowed", ClientIp());
                pendingStore.Clear(HttpContext);
                return RedirectWithError(pending.RedirectUri, "access_denied", "This account can't connect AI agents.", pending.State);
            }

            pending.UserId = user.Normal.Public.UserID;
            pendingStore.Save(HttpContext, pending);
            await audit.SignedIn(user, pending.ClientId, pending.ClientName, "azure", ClientIp());

            return ConsentPage(pending, user);
        }

        [HttpPost("signin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignIn([FromForm] string? username, [FromForm] string? password, [FromForm] string? mfaCode)
        {
            var pending = pendingStore.Load(HttpContext);
            if (pending == null)
                return ErrorPage("This sign-in has expired. Start again from the app.");

            if (IsAzureMode() || pending.Nonce != null || pending.AzureVerified)
                return ErrorPage("This site signs in with Microsoft. Start again from the app.");

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var login = (username ?? string.Empty).Trim();

            if (!rateLimiter.TryAcquire("signin-ip:" + ip, 20, TimeSpan.FromMinutes(15))
                || !rateLimiter.TryAcquire("signin-user:" + login.ToLowerInvariant(), 10, TimeSpan.FromMinutes(15)))
                return SignInPage(pending, login, "Too many attempts. Wait a few minutes and try again.");

            if (login.Length == 0 || string.IsNullOrEmpty(password))
                return SignInPage(pending, login, "Enter your username and password.");

            var user = await credentialHelper.FindUser(login);
            if (user == null || !await credentialHelper.IsPasswordCorrect(password, user))
            {
                await audit.SignInFailed(login, pending.ClientId, pending.ClientName, "bad_password", ip);
                return SignInPage(pending, login, "Check your username and password and try again.");
            }

            if (CredentialHelper.HasTotp(user))
            {
                if (string.IsNullOrWhiteSpace(mfaCode))
                    return SignInPage(pending, login, null, showMfa: true);

                if (!credentialHelper.ValidateTotp(user.Server.TOTPDevices, mfaCode))
                {
                    await audit.SignInFailed(login, pending.ClientId, pending.ClientName, "bad_totp", ip);
                    return SignInPage(pending, login, "That code didn't work. Try the current code from your authenticator app.", showMfa: true);
                }
            }

            if (!AgentUserPolicy.IsAllowed(user))
            {
                await audit.SignInFailed(login, pending.ClientId, pending.ClientName, "not_allowed", ip);
                pendingStore.Clear(HttpContext);
                return RedirectWithError(pending.RedirectUri, "access_denied", "This account can't connect AI agents.", pending.State);
            }

            pending.UserId = user.Normal.Public.UserID;
            pendingStore.Save(HttpContext, pending);
            await audit.SignedIn(user, pending.ClientId, pending.ClientName, "form", ip);

            return ConsentPage(pending, user);
        }

        [HttpPost("consent")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Consent([FromForm] string? decision)
        {
            var pending = pendingStore.Load(HttpContext);
            if (pending == null || string.IsNullOrEmpty(pending.UserId) || pending.AzureVerified != IsAzureMode())
                return ErrorPage("This sign-in has expired. Start again from the app.");

            pendingStore.Clear(HttpContext);

            if (decision != "approve")
                return RedirectWithError(pending.RedirectUri, "access_denied", "The request was denied.", pending.State);

            var user = await userPolicy.GetAllowedUser(pending.UserId.ToGuid());
            if (user == null)
                return RedirectWithError(pending.RedirectUri, "access_denied", "This account can't connect AI agents.", pending.State);

            var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

            await codeProvider.Save(code, new StoredOAuthCode()
            {
                ClientID = pending.ClientId,
                UserID = user.Normal.Public.UserID.ToGuid(),
                RedirectUri = pending.RedirectUri,
                CodeChallenge = pending.CodeChallenge,
                ExpiresOnUTC = DateTime.UtcNow.Add(CodeLifetime),
            });

            logger.LogInformation("OAuth code issued to client {ClientId} for user {UserId}", pending.ClientId, user.Normal.Public.UserID);

            var query = new Dictionary<string, string?>()
            {
                ["code"] = code,
                ["iss"] = PublicUrl.GetBaseUrl(Request, settings),
            };

            if (pending.State != null)
                query["state"] = pending.State;

            return Redirect(QueryHelpers.AddQueryString(pending.RedirectUri, query));
        }

        private string ClientIp()
        {
            return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }

        private bool IsAzureMode()
        {
            return string.Equals(settings.OAuthSignInMode?.Trim(), "azure", StringComparison.OrdinalIgnoreCase);
        }

        private IActionResult StartAzureSignIn(PendingAuthorization pending)
        {
            if (string.IsNullOrWhiteSpace(settings.MicrosoftLoginUrl) || !OAuthHandoffTicket.IsConfigured)
            {
                logger.LogError("OAuth Microsoft sign-in needs AppSettings__MicrosoftLoginUrl and {KeyName} to be set", OAuthHandoffTicket.KEY_ENVIRONMENT_NAME);
                return ErrorPage("Sign-in isn't set up for this site yet.");
            }

            pending.Nonce = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            pendingStore.Save(HttpContext, pending);

            var query = new Dictionary<string, string?>()
            {
                ["returnUrl"] = PublicUrl.GetBaseUrl(Request, settings) + "/oauth/authorize/azure",
                ["nonce"] = pending.Nonce,
            };

            return Redirect(QueryHelpers.AddQueryString(settings.MicrosoftLoginUrl, query));
        }

        private string McpResource()
        {
            return PublicUrl.GetBaseUrl(Request, settings) + "/mcp";
        }

        private IActionResult SignInPage(PendingAuthorization pending, string? userName = null, string? error = null, bool showMfa = false)
        {
            return View("SignIn", new AuthorizeViewModel()
            {
                ClientName = pending.ClientName,
                RedirectHost = new Uri(pending.RedirectUri).Host,
                UserName = userName,
                ShowMfa = showMfa,
                Error = error,
            });
        }

        private IActionResult ConsentPage(PendingAuthorization pending, UserRecord user)
        {
            return View("Consent", new AuthorizeViewModel()
            {
                ClientName = pending.ClientName,
                RedirectHost = new Uri(pending.RedirectUri).Host,
                UserDisplayName = user.Normal.Public.Data.DisplayName,
                UserName = user.Normal.Public.Data.UserName,
            });
        }

        private IActionResult ErrorPage(string message)
        {
            Response.StatusCode = 400;
            return View("Error", new AuthorizeViewModel() { Error = message });
        }

        private IActionResult RedirectWithError(string redirectUri, string error, string description, string? state)
        {
            var query = new Dictionary<string, string?>()
            {
                ["error"] = error,
                ["error_description"] = description,
                ["iss"] = PublicUrl.GetBaseUrl(Request, settings),
            };

            if (state != null)
                query["state"] = state;

            return Redirect(QueryHelpers.AddQueryString(redirectUri, query));
        }
    }
}
