using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    public interface ILinkedRolesService
    {
        Task<LinkedRolesResult> PushTier(string userId, int tier, CancellationToken cancel = default);
    }
}
