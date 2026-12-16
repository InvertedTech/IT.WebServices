using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    public interface ILinkedRolesService
    {
        Task<LinkedRolesResult> PushTier(string userId, int tier, DateTime? memberSince, CancellationToken cancel = default);

        // Works out the member's tier from their current subscription (database, not their login token) and pushes it.
        Task<LinkedRolesResult<TierPush>> PushCurrentTier(string userId, CancellationToken cancel = default);

        // Removes the member's roles on Discord, revokes the tokens, and deletes the link. False when there was no link.
        Task<bool> Unlink(string userId, CancellationToken cancel = default);

        Task<LinkedRolesResult> RefreshLinkTokens(string userId, CancellationToken cancel = default);
    }
}
