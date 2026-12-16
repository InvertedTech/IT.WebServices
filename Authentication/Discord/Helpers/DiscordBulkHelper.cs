using IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs;
using IT.WebServices.Fragments.Authentication.Discord;
using System.Collections.Concurrent;

namespace IT.WebServices.Authentication.Services.Discord.Helpers
{
    public class DiscordBulkHelper
    {
        private readonly IServiceProvider serviceProvider;
        private readonly ConcurrentDictionary<DiscordBulkAction, IDiscordBulkJob> jobs = new();
        private readonly object startLock = new();

        public DiscordBulkHelper(IServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider;
        }

        public List<DiscordBulkActionProgress> GetActions()
        {
            return jobs.Values.Select(j => j.Progress).ToList();
        }

        public List<DiscordBulkActionProgress> StartAction(DiscordBulkAction action, ONUser user)
        {
            lock (startLock)
            {
                if (jobs.TryGetValue(action, out var current) && !current.Progress.IsCompletedOrCanceled)
                    return GetActions();

                var job = GetNewJob(action);
                if (job == null)
                    return GetActions();

                jobs[action] = job;
                job.Start(user);
            }

            return GetActions();
        }

        public List<DiscordBulkActionProgress> CancelAction(DiscordBulkAction action, ONUser user)
        {
            if (jobs.TryGetValue(action, out var job) && !job.Progress.IsCompletedOrCanceled)
                job.Cancel(user);

            return GetActions();
        }

        private IDiscordBulkJob? GetNewJob(DiscordBulkAction action)
        {
            return action switch
            {
                DiscordBulkAction.SyncAllTiers => serviceProvider.GetService<SyncAllTiers>(),
                DiscordBulkAction.RetryFailed => serviceProvider.GetService<RetryFailed>(),
                DiscordBulkAction.RefreshExpiringTokens => serviceProvider.GetService<RefreshExpiringTokens>(),
                _ => null,
            };
        }
    }
}
