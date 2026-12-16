namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    public sealed record TierPush(
            int Tier,
            DateTime? MemberSince
        );
}
