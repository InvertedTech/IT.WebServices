namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    // Whether this host can run Discord linked roles at all (the Auth:Discord encryption key is valid).
    // Whether it's switched on is a separate, live check: DiscordSettingsReader.Current.
    public sealed record DiscordLinkedRolesState(bool Enabled, IReadOnlyList<string> Problems);
}
