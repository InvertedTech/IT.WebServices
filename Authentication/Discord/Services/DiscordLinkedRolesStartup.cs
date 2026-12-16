using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    // Registers the tier field with Discord whenever the settings become usable, or the app or
    // bot token changes, so turning Discord on in the admin panel needs no restart.
    // Logs why it's off only when the reason changes. Never throws, so Discord can't take the host down.
    public class DiscordLinkedRolesStartup : BackgroundService
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

        private readonly DiscordLinkedRolesState state;
        private readonly IServiceProvider services;
        private readonly ILogger log;

        private string? registeredFor;
        private string? lastProblem;

        public DiscordLinkedRolesStartup(DiscordLinkedRolesState state, IServiceProvider services, ILogger<DiscordLinkedRolesStartup> log)
        {
            this.state = state;
            this.services = services;
            this.log = log;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!state.Enabled)
            {
                log.LogWarning("Discord linked roles is off: {Problems}", string.Join("; ", state.Problems));
                return;
            }

            var reader = services.GetRequiredService<DiscordSettingsReader>();

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Check(reader, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Discord tier field check failed");
                }

                try
                {
                    await Task.Delay(CheckEvery, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task Check(DiscordSettingsReader reader, CancellationToken cancel)
        {
            var (settings, problems) = reader.Read();
            if (settings == null)
            {
                var problem = string.Join("; ", problems);
                if (problem != lastProblem)
                    log.LogInformation("Discord linked roles is off: {Problems}", problem);

                lastProblem = problem;
                registeredFor = null;
                return;
            }

            lastProblem = null;

            var fingerprint = settings.ClientId + "|" + settings.BotToken + "|" + string.Join(",", LinkedRolesClient.AllFields.Select(f => f.Key));
            if (fingerprint == registeredFor)
                return;

            var client = services.GetRequiredService<LinkedRolesClient>();
            var registered = await client.RegisterMetadata(LinkedRolesClient.AllFields, cancel);

            if (registered.IsOk)
            {
                registeredFor = fingerprint;
                log.LogInformation("Discord tier field registered");
            }
            else
            {
                log.LogError("Discord tier field not registered: {Status} {Error}; retrying in a minute", registered.Status, registered.Error);
            }
        }
    }
}
