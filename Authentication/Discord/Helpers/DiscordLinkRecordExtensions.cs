using Google.Protobuf.WellKnownTypes;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Fragments.Authentication.Discord;

namespace IT.WebServices.Authentication.Services.Discord.Helpers
{
    public static class DiscordLinkRecordExtensions
    {
        public static DiscordLinkRecord ToRecord(this DiscordLink link)
        {
            var record = new DiscordLinkRecord
            {
                UserID = link.UserID,
                DiscordUserID = link.DiscordUserID,
                DiscordUserName = link.DiscordUserName ?? "",
                LinkedOnUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(link.LinkedOnUTC, DateTimeKind.Utc)),
                TokenExpiresOnUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(link.TokenExpiresOnUTC, DateTimeKind.Utc)),
                PushedTier = link.PushedTier ?? 0,
                LastError = link.LastError ?? "",
            };

            if (link.PushedOnUTC != null)
                record.PushedOnUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(link.PushedOnUTC.Value, DateTimeKind.Utc));

            if (link.PushedMemberSince != null)
                record.PushedMemberSinceUTC = Timestamp.FromDateTime(DateTime.SpecifyKind(link.PushedMemberSince.Value, DateTimeKind.Utc));

            return record;
        }
    }
}
