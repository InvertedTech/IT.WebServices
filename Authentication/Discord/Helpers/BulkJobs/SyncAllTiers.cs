using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;
using IT.WebServices.Fragments.Authentication.Discord;

namespace IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs
{
    public class SyncAllTiers : DiscordBulkJob
    {
        public SyncAllTiers(ILinkedRolesProvider provider, ILinkedRolesService linkedRoles, ILogger<SyncAllTiers> log)
            : base(DiscordBulkAction.SyncAllTiers, provider, linkedRoles, log)
        {
        }

        protected override bool Include(DiscordLink link) => true;

        protected override async Task<Outcome> Process(DiscordLink link, CancellationToken cancel)
        {
            var result = await WithRateLimitRetry(() => linkedRoles.PushCurrentTier(link.UserID, cancel), cancel);

            if (result.IsOk && result.Value != null && link.PushedTier == result.Value.Tier && link.PushedMemberSince == result.Value.MemberSince && link.LastError == null)
                return Outcome.Skipped;

            return FromStatus(result.Status);
        }
    }
}
