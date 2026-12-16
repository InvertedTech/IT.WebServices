namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    // Bound from the "Auth:Discord" config section (env: Auth__Discord__TokenEncryptionKey).
    // Kept out of the settings service: changing or losing it makes every stored token unreadable.
    public class DiscordAuthSettings
    {
        public const string SectionName = "Auth:Discord";

        public string TokenEncryptionKey { get; set; } = "";
    }
}
