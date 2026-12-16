using IT.WebServices.Fragments.Authentication.Discord;

namespace IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs
{
    public interface IDiscordBulkJob
    {
        DiscordBulkActionProgress Progress { get; }

        void Cancel(ONUser user);
        void Start(ONUser user);
    }
}
