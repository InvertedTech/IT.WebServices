using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Helpers;
using IT.WebServices.Models;
using Microsoft.Extensions.Options;

namespace IT.WebServices.Authentication.Services.Discord.Helpers
{
    // Reads the Discord settings from the settings service on each call, so changes in the
    // admin panel apply without a restart (SettingsHelper refreshes every 10 seconds).
    public class DiscordSettingsReader
    {
        public const string CallbackPath = "/api/discord/callback";

        private readonly SettingsHelper settingsHelper;
        private readonly AppSettings appSettings;

        public DiscordSettingsReader(SettingsHelper settingsHelper, IOptions<AppSettings> appSettings)
        {
            this.settingsHelper = settingsHelper;
            this.appSettings = appSettings.Value;
        }

        // Null when Discord is off or incomplete.
        public LinkedRolesSettings? Current => Read().Settings;

        public (LinkedRolesSettings? Settings, IReadOnlyList<string> Problems) Read()
        {
            if (!(settingsHelper.Public?.Discord?.App?.Enabled ?? false))
                return (null, ["turned off in settings"]);

            var owner = settingsHelper.Owner?.Discord?.App;
            if (owner == null)
                return (null, ["no Discord owner settings"]);

            var redirectUri = owner.RedirectUri;
            if (string.IsNullOrWhiteSpace(redirectUri) && !string.IsNullOrWhiteSpace(appSettings.PublicBaseUrl))
                redirectUri = appSettings.PublicBaseUrl.Trim().TrimEnd('/') + CallbackPath;

            var settings = new LinkedRolesSettings(
                owner.ClientID,
                owner.ClientSecret,
                owner.BotToken,
                redirectUri ?? "",
                owner.PlatformName,
                owner.LoginUrl,
                owner.DoneUrl);

            var missing = settings.MissingValues().ToList();
            if (missing.Count > 0)
                return (null, [$"not set: {string.Join(", ", missing)}"]);

            return (settings, []);
        }
    }
}
