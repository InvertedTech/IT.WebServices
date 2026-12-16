using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;
using IT.WebServices.Fragments.Authentication.Discord;

namespace IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs
{
    public class RefreshExpiringTokens : DiscordBulkJob
    {
        private static readonly TimeSpan Window = TimeSpan.FromDays(3);

        public RefreshExpiringTokens(ILinkedRolesProvider provider, ILinkedRolesService linkedRoles, ILogger<RefreshExpiringTokens> log)
            : base(DiscordBulkAction.RefreshExpiringTokens, provider, linkedRoles, log)
        {
        }

        protected override bool Include(DiscordLink link) => link.TokenExpiresOnUTC <= DateTime.UtcNow.Add(Window);

        protected override async Task<Outcome> Process(DiscordLink link, CancellationToken cancel)
        {
            var result = await WithRateLimitRetry(() => linkedRoles.RefreshLinkTokens(link.UserID, cancel), cancel);
            return FromStatus(result.Status);
        }
    }
}
