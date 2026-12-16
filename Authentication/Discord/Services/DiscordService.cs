using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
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
        private readonly DiscordLinkedRolesState state;

        public DiscordService(ILogger<DiscordService> log, ONUserHelper userHelper, OfflineHelper offlineHelper, ILinkedRolesProvider linkedRolesProvider, DiscordSettingsReader settingsReader, DiscordLinkedRolesState state)
        {
            this.log = log;
            this.userHelper = userHelper;
            this.offlineHelper = offlineHelper;
            this.linkedRolesProvider = linkedRolesProvider;
            this.settingsReader = settingsReader;
            this.state = state;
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

                if (!state.Enabled || settingsReader.Current == null)
                    return new GetOwnDiscordConnectionResponse
                    {
                        Status = DiscordConnectionStatus.NotConfigured,
                        Error = GenericErrorExtensions.CreateNoError()
                    };

                var link = await linkedRolesProvider.GetByUserID(userHelper.MyUserId.ToString(), context.CancellationToken);
                if (link == null)
                    return new GetOwnDiscordConnectionResponse
                    {
                        Status = DiscordConnectionStatus.NotLinked,
                        Error = GenericErrorExtensions.CreateNoError()
                    };

                return new GetOwnDiscordConnectionResponse
                {
                    Status = DiscordConnectionStatus.Linked,
                    Record = link.ToRecord(),
                    Error = GenericErrorExtensions.CreateNoError()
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
