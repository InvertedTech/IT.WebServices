using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Fragments;
using IT.WebServices.Fragments.Authentication.Discord;
using IT.WebServices.Helpers;
using Microsoft.AspNetCore.Authorization;
using System;
using System.Collections.Generic;
using System.Text;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    public class DiscordService : DiscordInterface.DiscordInterfaceBase
    {
        private readonly ILogger log;
        private readonly ONUserHelper userHelper;
        private readonly OfflineHelper offlineHelper;
        private readonly ILinkedRolesProvider linkedRolesProvider;
        private readonly DiscordSettingsReader settingsReader;

        public DiscordService(ILogger<DiscordService> log, ONUserHelper userHelper, OfflineHelper offlineHelper, ILinkedRolesProvider linkedRolesProvider, DiscordSettingsReader settingsReader)
        {
            this.log = log;
            this.userHelper = userHelper;
            this.offlineHelper = offlineHelper;
            this.linkedRolesProvider = linkedRolesProvider;
            this.settingsReader = settingsReader;
        }

        [Authorize]
        public override async Task<GetOwnDiscordConnectionResponse> GetOwnDiscordConnection(GetOwnDiscordConnectionRequest request, ServerCallContext context)
        {
            try
            {
                if (offlineHelper.IsOffline)
                    return new GetOwnDiscordConnectionResponse
                    {
                        Error = GenericErrorExtensions.CreateOfflineError()
                    };

                var link = await linkedRolesProvider.GetByUserID(userHelper.MyUserId.ToString(), context.CancellationToken);
                if (link == null)
                {
                    log.LogWarning("No Discord link found for user {UserID}", userHelper.MyUserId);
                    return new GetOwnDiscordConnectionResponse
                    {
                        Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnauthorized, "No Discord link found for user")
                    };
                }

                // TODO: Calculate Status based on token expiration and last error, and return that in the response. For now, just return the link data.
                return new GetOwnDiscordConnectionResponse
                {
                    Record = new DiscordLinkRecord
                    {
                        UserID = link.UserID,
                        DiscordUserID = link.DiscordUserID,
                        DiscordUserName = link.DiscordUserName ?? "",
                        LinkedOnUTC = Timestamp.FromDateTime(link.LinkedOnUTC),
                        TokenExpiresOnUTC =Timestamp.FromDateTime(link.TokenExpiresOnUTC),
                        PushedTier = link.PushedTier ?? 0,
                        PushedOnUTC = link.PushedOnUTC?.ToTimestamp() ?? Timestamp.FromDateTime(DateTime.MinValue),
                        LastError = link.LastError ?? ""
                    }
                };
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in GetOwnDiscordConnection");
                return new GetOwnDiscordConnectionResponse
                {
                    Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "An internal error occurred.")
                };
            }
        }
    }
}
