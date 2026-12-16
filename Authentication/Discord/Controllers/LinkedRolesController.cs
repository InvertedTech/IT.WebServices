using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace IT.WebServices.Authentication.Services.Discord.Controllers
{
    // The redirect URI (settings, or {PublicBaseUrl}/api/discord/callback) must be listed in the Discord app.
    [Authorize]
    [ApiController]
    [Route("api/discord")]
    public class LinkedRolesController : ControllerBase
    {
        private readonly LinkedRolesClient client;
        private readonly ILinkedRolesProvider provider;
        private readonly ILinkedRolesService service;
        private readonly TokenProtector protector;
        private readonly LinkStateStore linkState;
        private readonly ONUserHelper userHelper;
        private readonly DiscordSettingsReader reader;
        private readonly ILogger log;

        // Sent to DoneUrl as ?discord=<outcome>
        public static class LinkOutcome
        {
            public const string Linked = "linked";
            public const string Cancelled = "cancelled";
            public const string Expired = "expired";
            public const string SignedOut = "signedout";
            public const string Taken = "taken";
            public const string Error = "error";
        }

        public LinkedRolesController(LinkedRolesClient client, ILinkedRolesProvider provider, ILinkedRolesService service, TokenProtector protector, LinkStateStore linkState, ONUserHelper userHelper, DiscordSettingsReader reader, ILogger<LinkedRolesController> log)
        {
            this.client = client;
            this.provider = provider;
            this.service = service;
            this.protector = protector;
            this.linkState = linkState;
            this.userHelper = userHelper;
            this.reader = reader;
            this.log = log;
        }

        // Anonymous so a signed-out visitor is sent to LoginUrl instead of getting a bare 401.
        [AllowAnonymous]
        [HttpGet("link")]
        public IActionResult StartLink()
        {
            if (reader.Current == null)
                return NotFound();

            Response.Headers.CacheControl = "no-store";

            if (!userHelper.IsLoggedIn)
                return Redirect(LoginRedirect());

            var state = linkState.Begin(HttpContext, userHelper.MyUserId.ToString());

            log.LogInformation("Discord link started for user {UserID}", userHelper.MyUserId);

            return Redirect(client.BuildAuthorizeUrl(state));
        }

        // Anonymous so a member whose site session expired on Discord gets a message, not a 401.
        [AllowAnonymous]
        [HttpGet("callback")]
        public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken cancel)
        {
            if (reader.Current == null)
                return NotFound();

            Response.Headers.CacheControl = "no-store";

            // Single-use whatever happens next.
            var saved = linkState.Load(HttpContext);
            linkState.Clear(HttpContext);

            // Missing or expired: took longer than 10 minutes, or finished in another browser.
            if (saved == null)
                return Done(LinkOutcome.Expired);

            if (!LinkStateStore.StatesMatch(saved.State, state))
            {
                log.LogWarning("Discord callback state mismatch for user {UserID}", saved.UserId);
                return Done(LinkOutcome.Error);
            }

            if (!userHelper.IsLoggedIn)
                return Done(LinkOutcome.SignedOut);

            var userId = userHelper.MyUserId.ToString();
            if (userId != saved.UserId)
            {
                log.LogWarning("Discord callback for user {UserID} but the link was started by {StartedBy}", userId, saved.UserId);
                return Done(LinkOutcome.Error);
            }

            if (!string.IsNullOrEmpty(error))
            {
                if (error == "access_denied")
                    return Done(LinkOutcome.Cancelled);

                log.LogWarning("Discord returned {Error} to the callback for user {UserID}", error, userId);
                return Done(LinkOutcome.Error);
            }

            if (string.IsNullOrEmpty(code))
                return Done(LinkOutcome.Error);

            try
            {
                var exchanged = await client.ExchangeCode(code, cancel);
                if (!exchanged.IsOk || exchanged.Value == null)
                {
                    log.LogWarning("Discord code exchange failed for user {UserID}: {Status} {Error}", userId, exchanged.Status, exchanged.Error);
                    return Done(LinkOutcome.Error);
                }
                var tokens = exchanged.Value;

                var discordUser = await client.GetDiscordUserId(tokens.AccessToken, cancel);
                if (!discordUser.IsOk || discordUser.Value == null)
                {
                    log.LogWarning("Discord user lookup failed for user {UserID}: {Status} {Error}", userId, discordUser.Status, discordUser.Error);
                    await client.Revoke(tokens.RefreshToken, cancel);
                    return Done(LinkOutcome.Error);
                }
                var discordUserId = discordUser.Value;

                // Save would otherwise overwrite the other member's row. Moving a link is a staff action.
                var other = await provider.GetByDiscordUserID(discordUserId, cancel);
                if (other != null && other.UserID != userId)
                {
                    log.LogWarning("Discord account {DiscordUserID} is already linked to user {OtherUserID}; refused for user {UserID}", discordUserId, other.UserID, userId);
                    await client.Revoke(tokens.RefreshToken, cancel);
                    return Done(LinkOutcome.Taken);
                }

                // Switching Discord accounts: take the roles off the old one, or nothing ever will.
                var existing = await provider.GetByUserID(userId, cancel);
                var sameAccount = existing != null && existing.DiscordUserID == discordUserId;
                if (existing != null && !sameAccount)
                    await ClearLinkBestEffort(existing, cancel);

                await provider.Save(new DiscordLink
                {
                    UserID = userId,
                    DiscordUserID = discordUserId,
                    DiscordUserName = sameAccount ? existing!.DiscordUserName : null,
                    LinkedOnUTC = sameAccount ? existing!.LinkedOnUTC : DateTime.UtcNow,
                    AccessTokenEnc = protector.Protect(tokens.AccessToken),
                    RefreshTokenEnc = protector.Protect(tokens.RefreshToken),
                    TokenExpiresOnUTC = tokens.ExpiresOnUTC,
                }, cancel);

                // A failed push keeps the link; PushTier records LastError for a retry.
                // The tier is the monthly subscription in whole dollars, so role thresholds read as prices.
                var dollars = (int)((userHelper.MyUser?.SubscriptionLevel ?? 0) / 100);
                await service.PushTier(userId, dollars, cancel);

                log.LogInformation("Discord account {DiscordUserID} linked to user {UserID}", discordUserId, userId);

                return Done(LinkOutcome.Linked);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in Discord callback for user {UserID}", userId);
                return Done(LinkOutcome.Error);
            }
        }

        [HttpPost("unlink")]
        public async Task<IActionResult> Unlink(CancellationToken cancel)
        {
            if (reader.Current == null)
                return NotFound();

            // The site login cookie rides along on cross-site requests, so another site could
            // otherwise post here and unlink a member. Browsers mark those requests cross-site.
            if (Request.Headers["Sec-Fetch-Site"] == "cross-site")
                return StatusCode(StatusCodes.Status403Forbidden);

            var userId = userHelper.MyUserId.ToString();

            try
            {
                var link = await provider.GetByUserID(userId, cancel);
                if (link == null)
                    return Ok(new { unlinked = false });

                // The row goes even if Discord fails: the member asked to unlink.
                await ClearLinkBestEffort(link, cancel);
                await provider.Delete(link, cancel);

                log.LogInformation("Discord account {DiscordUserID} unlinked from user {UserID}", link.DiscordUserID, userId);

                return Ok(new { unlinked = true });
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error unlinking Discord for user {UserID}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }

        // Removes the link's roles on Discord and revokes its tokens. Never throws.
        private async Task ClearLinkBestEffort(DiscordLink link, CancellationToken cancel)
        {
            try
            {
                var access = protector.Unprotect(link.AccessTokenEnc);
                var refresh = protector.Unprotect(link.RefreshTokenEnc);

                var cleared = await client.ClearRoleConnection(access, cancel);

                // Expired access token: refresh once and retry. The link is going away, so the new pair isn't saved.
                if (cleared.Status == LinkedRolesStatus.Unauthorized)
                {
                    var renewed = await client.Refresh(refresh, cancel);
                    if (renewed.IsOk && renewed.Value != null)
                    {
                        refresh = renewed.Value.RefreshToken;
                        cleared = await client.ClearRoleConnection(renewed.Value.AccessToken, cancel);
                    }
                }

                if (!cleared.IsOk)
                    log.LogWarning("Could not clear roles for Discord account {DiscordUserID}: {Status} {Error}", link.DiscordUserID, cleared.Status, cleared.Error);

                await client.Revoke(refresh, cancel);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Error clearing Discord link {DiscordUserID} for user {UserID}", link.DiscordUserID, link.UserID);
            }
        }

        // LoginUrl may contain {returnUrl}; it is replaced with this service's /link address.
        private LinkedRolesSettings settings => reader.Current ?? throw new InvalidOperationException("Discord linked roles is not configured");

        private string LoginRedirect()
        {
            const string placeholder = "{returnUrl}";
            if (!settings.LoginUrl.Contains(placeholder))
                return settings.LoginUrl;

            var back = new Uri(new Uri(settings.RedirectUri), "link").ToString();
            return settings.LoginUrl.Replace(placeholder, Uri.EscapeDataString(back));
        }

        private IActionResult Done(string outcome)
        {
            return Redirect(QueryHelpers.AddQueryString(settings.DoneUrl, "discord", outcome));
        }
    }
}
