using IT.WebServices.Authentication.Services.Data;
using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Helpers;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IMembershipDataProvider = IT.WebServices.Dashboard.Services.Data.IMembershipDataProvider;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    public class LinkedRolesService : ILinkedRolesService
    {
        private readonly LinkedRolesClient client;
        private readonly ILinkedRolesProvider provider;
        private readonly TokenProtector protector;
        private readonly IUserDataProvider users;
        private readonly DiscordSettingsReader reader;
        private readonly ClaimsClient claims;
        private readonly IServiceProvider services;
        private readonly ILogger log;
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> userLocks = new();

        public LinkedRolesService(LinkedRolesClient client, ILinkedRolesProvider provider, TokenProtector protector, IUserDataProvider users, DiscordSettingsReader reader, ClaimsClient claims, IServiceProvider services, ILogger<LinkedRolesService> log)
        {
            this.client = client;
            this.provider = provider;
            this.protector = protector;
            this.users = users;
            this.reader = reader;
            this.claims = claims;
            this.services = services;
            this.log = log;
        }

        public async Task<LinkedRolesResult<TierPush>> PushCurrentTier(string userId, CancellationToken cancel = default)
        {
            if (!Guid.TryParse(userId, out var id))
                return new LinkedRolesResult<TierPush>(LinkedRolesStatus.Failed, null, "Invalid user ID");

            if (reader.Current == null)
                return new LinkedRolesResult<TierPush>(LinkedRolesStatus.NotConfigured, null, "Discord linked roles is not configured");

            var userClaims = await claims.GetOtherClaims(id);
            var level = userClaims.FirstOrDefault(c => c.Name == ONUser.SubscriptionLevelType);
            var cents = level != null && uint.TryParse(level.Value, out var parsed) ? parsed : 0;
            var tier = (int)(cents / 100);

            var memberSince = await GetMemberSince(userId);

            var result = await PushTier(userId, tier, memberSince, cancel);
            return new LinkedRolesResult<TierPush>(result.Status, new TierPush(tier, memberSince), result.Error);
        }

        private async Task<DateTime?> GetMemberSince(string userId)
        {
            var membership = services.GetService<IMembershipDataProvider>();
            if (membership == null)
                return null;

            try
            {
                var ledger = await membership.GetLedger();
                if (!ledger.Members.TryGetValue(userId, out var member))
                    return null;

                var spell = member.SpellAt(DateTime.UtcNow);
                return spell == null ? null : DateTime.SpecifyKind(spell.Start, DateTimeKind.Utc);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Could not read membership history for user {UserID}", userId);
                return null;
            }
        }

        public async Task<bool> Unlink(string userId, CancellationToken cancel = default)
        {
            var gate = userLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancel);
            try
            {
                var link = await provider.GetByUserID(userId, cancel);
                if (link == null)
                    return false;

                await ClearLinkBestEffort(link, cancel);
                await provider.Delete(link, cancel);

                log.LogInformation("Discord account {DiscordUserID} unlinked from user {UserID}", link.DiscordUserID, userId);
                return true;
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<LinkedRolesResult> RefreshLinkTokens(string userId, CancellationToken cancel = default)
        {
            if (reader.Current == null)
                return new LinkedRolesResult(LinkedRolesStatus.NotConfigured, "Discord linked roles is not configured");

            var gate = userLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancel);
            try
            {
                var link = await provider.GetByUserID(userId, cancel);
                if (link == null)
                    return new LinkedRolesResult(LinkedRolesStatus.Failed, "No Discord link found for user");

                var renewed = await RefreshTokens(link, cancel);
                return new LinkedRolesResult(renewed.Status, renewed.Error);
            }
            finally
            {
                gate.Release();
            }
        }

        private async Task ClearLinkBestEffort(DiscordLink link, CancellationToken cancel)
        {
            try
            {
                var access = protector.Unprotect(link.AccessTokenEnc);
                var refresh = protector.Unprotect(link.RefreshTokenEnc);

                var cleared = await client.ClearRoleConnection(access, cancel);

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

        public async Task<LinkedRolesResult> PushTier(string userId, int tier, DateTime? memberSince, CancellationToken cancel = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(tier);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(tier, ushort.MaxValue);

            if (reader.Current == null)
                return new LinkedRolesResult(LinkedRolesStatus.NotConfigured, "Discord linked roles is not configured");

            var gate = userLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancel);
            try
            {
                var link = await provider.GetByUserID(userId, cancel);
                if (link == null)
                {
                    log.LogWarning("No Discord link found for user {UserID}", userId);
                    return new LinkedRolesResult(LinkedRolesStatus.Unauthorized, "No Discord link found for user");
                }

                if (link.PushedTier == tier && link.PushedMemberSince == memberSince && link.LastError == null)
                {
                    log.LogInformation("Tier {Tier} already pushed for user {UserID}", tier, userId);
                    return new LinkedRolesResult(LinkedRolesStatus.Ok);
                }

                string accessToken;
                try
                {
                    accessToken = protector.Unprotect(link.AccessTokenEnc);
                }
                catch (CryptographicException)
                {
                    return await Unreadable(link, cancel);
                }

                var platformUserName = await GetPlatformUserName(link);

                if (link.TokenExpiresOnUTC <= DateTime.UtcNow)
                {
                    var renewed = await RefreshTokens(link, cancel);
                    if (!renewed.IsOk)
                        return await Fail(link, renewed, cancel);

                    accessToken = renewed.Value!;
                }

                var pushed = await client.PushTier(accessToken, platformUserName, tier, memberSince, cancel);

                if (pushed.Status == LinkedRolesStatus.Unauthorized)
                {
                    var renewed = await RefreshTokens(link, cancel);
                    if (!renewed.IsOk)
                        return await Fail(link, renewed, cancel);

                    pushed = await client.PushTier(renewed.Value!, platformUserName, tier, memberSince, cancel);
                }

                if (!pushed.IsOk)
                    return await Fail(link, pushed, cancel);

                link.PushedTier = (ushort)tier;
                link.PushedMemberSince = memberSince;
                link.PushedOnUTC = DateTime.UtcNow;
                link.LastError = null;
                await provider.Save(link, cancel);

                return pushed;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error pushing tier for user {UserID}", userId);
                throw;
            }
            finally
            {
                gate.Release();
            }
        }

        private async Task<LinkedRolesResult<string>> RefreshTokens(DiscordLink link, CancellationToken cancel)
        {
            string refreshToken;
            try
            {
                refreshToken = protector.Unprotect(link.RefreshTokenEnc);
            }
            catch (CryptographicException)
            {
                var gone = await Unreadable(link, cancel);
                return new LinkedRolesResult<string>(gone.Status, null, gone.Error);
            }

            var refreshed = await client.Refresh(refreshToken, cancel);

            if (refreshed.Status == LinkedRolesStatus.InvalidGrant)
            {
                log.LogWarning("Discord refresh token rejected for user {UserID}; removing link", link.UserID);
                await provider.Delete(link, cancel);
                return new LinkedRolesResult<string>(LinkedRolesStatus.InvalidGrant, null, "Member must link Discord again");
            }

            if (!refreshed.IsOk || refreshed.Value == null)
                return new LinkedRolesResult<string>(refreshed.Status, null, refreshed.Error);

            var tokens = refreshed.Value;
            link.AccessTokenEnc = protector.Protect(tokens.AccessToken);
            link.RefreshTokenEnc = protector.Protect(tokens.RefreshToken);
            link.TokenExpiresOnUTC = tokens.ExpiresOnUTC;
            await provider.Save(link, cancel);

            return new LinkedRolesResult<string>(LinkedRolesStatus.Ok, tokens.AccessToken);
        }

        private async Task<string> GetPlatformUserName(DiscordLink link)
        {
            if (Guid.TryParse(link.UserID, out var id))
            {
                var user = await users.GetById(id);
                var userName = user?.Normal?.Public?.Data?.UserName;
                if (!string.IsNullOrWhiteSpace(userName))
                    return userName;
            }

            log.LogWarning("Site username not found for user {UserID}; using the Discord username", link.UserID);
            return link.DiscordUserName ?? "";
        }

        private async Task<LinkedRolesResult> Unreadable(DiscordLink link, CancellationToken cancel)
        {
            log.LogWarning("Stored Discord tokens unreadable for user {UserID}; removing link", link.UserID);
            await provider.Delete(link, cancel);
            return new LinkedRolesResult(LinkedRolesStatus.InvalidGrant, "Member must link Discord again");
        }

        private async Task<LinkedRolesResult> Fail(DiscordLink link, LinkedRolesResult result, CancellationToken cancel)
        {
            if (result.Status != LinkedRolesStatus.InvalidGrant)
            {
                log.LogWarning("Discord tier push failed for user {UserID}: {Status} {Error}", link.UserID, result.Status, result.Error);
                link.LastError = $"{result.Status}: {result.Error}";
                await provider.Save(link, cancel);
            }

            return new LinkedRolesResult(result.Status, result.Error);
        }
    }
}
