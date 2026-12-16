using IT.WebServices.Authentication.Services.Data;
using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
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
        private readonly ILogger log;
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> userLocks = new();

        public LinkedRolesService(LinkedRolesClient client, ILinkedRolesProvider provider, TokenProtector protector, IUserDataProvider users, DiscordSettingsReader reader, ILogger<LinkedRolesService> log)
        {
            this.client = client;
            this.provider = provider;
            this.protector = protector;
            this.users = users;
            this.reader = reader;
            this.log = log;
        }

        public async Task<LinkedRolesResult> PushTier(string userId, int tier, CancellationToken cancel = default)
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

                if (link.PushedTier == tier && link.LastError == null)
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

                var pushed = await client.PushTier(accessToken, platformUserName, tier, cancel);

                if (pushed.Status == LinkedRolesStatus.Unauthorized)
                {
                    var renewed = await RefreshTokens(link, cancel);
                    if (!renewed.IsOk)
                        return await Fail(link, renewed, cancel);

                    pushed = await client.PushTier(renewed.Value!, platformUserName, tier, cancel);
                }

                if (!pushed.IsOk)
                    return await Fail(link, pushed, cancel);

                link.PushedTier = (ushort)tier;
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
