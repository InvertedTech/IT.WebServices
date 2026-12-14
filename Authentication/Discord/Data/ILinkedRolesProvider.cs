using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;

namespace IT.WebServices.Authentication.Services.Discord.Data
{
    public interface ILinkedRolesProvider
    {
        Task Save(DiscordLink link, CancellationToken cancel = default);
        Task Delete(DiscordLink link, CancellationToken cancel = default);
        Task<DiscordLink?> GetByUserID(string userID, CancellationToken cancel = default);
        Task<DiscordLink?> GetByDiscordUserID(string discordUserID, CancellationToken cancel = default);
        Task<List<DiscordLink>> GetAll(CancellationToken cancel = default);
    }
}
