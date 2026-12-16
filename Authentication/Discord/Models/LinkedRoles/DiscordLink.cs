namespace IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles
{
    public class DiscordLink
    {
        public string UserID { get; set; } = "";
        public string DiscordUserID { get; set; } = "";
        public string? DiscordUserName { get; set; }
        public DateTime LinkedOnUTC { get; set; }
        public byte[] AccessTokenEnc { get; set; } = [];
        public byte[] RefreshTokenEnc { get; set; } = [];
        public DateTime TokenExpiresOnUTC { get; set; }
        public ushort? PushedTier { get; set; }
        public DateTime? PushedOnUTC { get; set; }
        public DateTime? PushedMemberSince { get; set; }
        public string? LastError { get; set; }
    }
}
