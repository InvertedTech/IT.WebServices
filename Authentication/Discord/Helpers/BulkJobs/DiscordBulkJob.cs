using Google.Protobuf.WellKnownTypes;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;
using IT.WebServices.Fragments.Authentication.Discord;

namespace IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs
{
    public abstract class DiscordBulkJob : IDiscordBulkJob
    {
        private static readonly TimeSpan PauseBetweenLinks = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan RateLimitWait = TimeSpan.FromSeconds(10);

        private readonly CancellationTokenSource cancel = new();

        protected readonly ILinkedRolesProvider provider;
        protected readonly ILinkedRolesService linkedRoles;
        protected readonly ILogger log;

        protected enum Outcome
        {
            Succeeded,
            Skipped,
            Failed,
            Removed,
        }

        protected DiscordBulkJob(DiscordBulkAction action, ILinkedRolesProvider provider, ILinkedRolesService linkedRoles, ILogger log)
        {
            this.provider = provider;
            this.linkedRoles = linkedRoles;
            this.log = log;

            Progress = new() { Action = action };
        }

        public DiscordBulkActionProgress Progress { get; }

        public void Cancel(ONUser user)
        {
            cancel.Cancel();

            Progress.CanceledOnUTC = Timestamp.FromDateTime(DateTime.UtcNow);
            Progress.CanceledBy = user.Id.ToString();
            Progress.StatusMessage = "Canceled";
        }

        public void Start(ONUser user)
        {
            Progress.CreatedOnUTC = Timestamp.FromDateTime(DateTime.UtcNow);
            Progress.CreatedBy = user.Id.ToString();
            Progress.Progress = 0;
            Progress.StatusMessage = "Starting";

            _ = Task.Run(() => Run(cancel.Token));
        }

        protected abstract bool Include(DiscordLink link);

        protected abstract Task<Outcome> Process(DiscordLink link, CancellationToken cancel);

        protected static Outcome FromStatus(LinkedRolesStatus status) => status switch
        {
            LinkedRolesStatus.Ok => Outcome.Succeeded,
            LinkedRolesStatus.InvalidGrant => Outcome.Removed,
            _ => Outcome.Failed,
        };

        protected async Task<T> WithRateLimitRetry<T>(Func<Task<T>> call, CancellationToken cancel) where T : LinkedRolesResult
        {
            var result = await call();
            if (result.Status != LinkedRolesStatus.RateLimited)
                return result;

            await Task.Delay(RateLimitWait, cancel);
            return await call();
        }

        private async Task Run(CancellationToken cancel)
        {
            try
            {
                var links = (await provider.GetAll(cancel)).Where(Include).ToList();

                Progress.Total = (uint)links.Count;
                Progress.StatusMessage = "Running";

                foreach (var link in links)
                {
                    cancel.ThrowIfCancellationRequested();

                    var outcome = await Process(link, cancel);
                    switch (outcome)
                    {
                        case Outcome.Succeeded: Progress.Succeeded++; break;
                        case Outcome.Skipped: Progress.Skipped++; break;
                        case Outcome.Removed: Progress.Removed++; break;
                        default: Progress.Failed++; break;
                    }

                    Progress.Processed++;
                    Progress.Progress = Progress.Processed * 100f / Progress.Total;

                    await Task.Delay(PauseBetweenLinks, cancel);
                }

                Progress.Progress = 100;
                Progress.StatusMessage = $"Done: {Progress.Succeeded} updated, {Progress.Skipped} unchanged, {Progress.Failed} failed, {Progress.Removed} removed";
                Progress.CompletedOnUTC = Timestamp.FromDateTime(DateTime.UtcNow);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Discord bulk action {Action} failed", Progress.Action);

                Progress.StatusMessage = "Failed: " + ex.Message;
                Progress.CompletedOnUTC = Timestamp.FromDateTime(DateTime.UtcNow);
            }
        }
    }
}
