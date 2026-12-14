namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    public sealed record LinkedRolesTokens(
            string AccessToken,
            string RefreshToken,
            DateTime ExpiresOnUTC
        );
}
