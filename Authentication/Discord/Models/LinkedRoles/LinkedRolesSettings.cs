namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    public sealed record LinkedRolesSettings(
            string ClientId,
            string ClientSecret,
            string BotToken,
            string RedirectUri,
            string PlatformName,
            string TokenEncryptionKey,
            string LoginUrl,
            string DoneUrl
        )
    {
        public const string SectionName = "LinkedRoles";

        public IEnumerable<string> MissingValues()
        {
            if (string.IsNullOrWhiteSpace(ClientId)) yield return nameof(ClientId);
            if (string.IsNullOrWhiteSpace(ClientSecret)) yield return nameof(ClientSecret);
            if (string.IsNullOrWhiteSpace(BotToken)) yield return nameof(BotToken);
            if (string.IsNullOrWhiteSpace(RedirectUri)) yield return nameof(RedirectUri);
            if (string.IsNullOrWhiteSpace(PlatformName)) yield return nameof(PlatformName);
            if (string.IsNullOrWhiteSpace(TokenEncryptionKey)) yield return nameof(TokenEncryptionKey);
            if (string.IsNullOrWhiteSpace(LoginUrl)) yield return nameof(LoginUrl);
            if (string.IsNullOrWhiteSpace(DoneUrl)) yield return nameof(DoneUrl);
        }
    }
}
