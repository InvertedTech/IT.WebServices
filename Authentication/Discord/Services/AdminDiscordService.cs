using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Fragments;
using IT.WebServices.Fragments.Authentication.Discord;
using IT.WebServices.Helpers;
using Microsoft.AspNetCore.Authorization;

namespace IT.WebServices.Authentication.Services.Discord.Services
{
    [Authorize(Roles = RoleAbilities.ROLE_IS_MEMBER_MANAGER_OR_HIGHER)]
    public class AdminDiscordService : AdminDiscordInterface.AdminDiscordInterfaceBase
    {
        private readonly ILogger log;
        private readonly OfflineHelper offlineHelper;
        private readonly ILinkedRolesProvider linkedRolesProvider;
        private readonly DiscordSettingsReader settingsReader;
        private readonly DiscordLinkedRolesState state;
        private readonly IServiceProvider services;
        private readonly DiscordBulkHelper bulkHelper;

        public AdminDiscordService(ILogger<AdminDiscordService> log, OfflineHelper offlineHelper, ILinkedRolesProvider linkedRolesProvider, DiscordSettingsReader settingsReader, DiscordLinkedRolesState state, IServiceProvider services, DiscordBulkHelper bulkHelper)
        {
            this.log = log;
            this.offlineHelper = offlineHelper;
            this.linkedRolesProvider = linkedRolesProvider;
            this.settingsReader = settingsReader;
            this.state = state;
            this.services = services;
            this.bulkHelper = bulkHelper;
        }

        public override async Task<GetOtherDiscordConnectionResponse> GetOtherDiscordConnection(GetOtherDiscordConnectionRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            if (!Guid.TryParse(request.UserID, out _))
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

            try
            {
                if (!state.Enabled || settingsReader.Current == null)
                    return new() { Status = DiscordConnectionStatus.NotConfigured, Error = GenericErrorExtensions.CreateNoError() };

                var link = await linkedRolesProvider.GetByUserID(request.UserID, context.CancellationToken);
                if (link == null)
                    return new() { Status = DiscordConnectionStatus.NotLinked, Error = GenericErrorExtensions.CreateNoError() };

                return new()
                {
                    Status = DiscordConnectionStatus.Linked,
                    Record = ToRecord(link),
                    Error = GenericErrorExtensions.CreateNoError(),
                };
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in GetOtherDiscordConnection for user {UserID}", request.UserID);
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "An internal error occurred.") };
            }
        }

        public override async Task<PushOtherTierResponse> PushOtherTier(PushOtherTierRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            if (!Guid.TryParse(request.UserID, out _))
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

            var linkedRoles = LinkedRoles;
            if (linkedRoles == null || settingsReader.Current == null)
                return new() { Error = NotConfiguredError() };

            try
            {
                var link = await linkedRolesProvider.GetByUserID(request.UserID, context.CancellationToken);
                if (link == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "No Discord link for this user") };

                var result = await linkedRoles.PushCurrentTier(request.UserID, context.CancellationToken);

                log.LogInformation("Admin {AdminID} pushed Discord tier {Tier} for user {UserID}: {Status}", ONUserHelper.ParseUser(context.GetHttpContext())?.Id, result.Value, request.UserID, result.Status);

                return new()
                {
                    Tier = (uint)result.Value,
                    Error = result.IsOk ? GenericErrorExtensions.CreateNoError() : ToError(result),
                };
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in PushOtherTier for user {UserID}", request.UserID);
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "An internal error occurred.") };
            }
        }

        public override async Task<UnlinkOtherResponse> UnlinkOther(UnlinkOtherRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            if (!Guid.TryParse(request.UserID, out _))
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

            var linkedRoles = LinkedRoles;
            if (linkedRoles == null || settingsReader.Current == null)
                return new() { Error = NotConfiguredError() };

            try
            {
                var removed = await linkedRoles.Unlink(request.UserID, context.CancellationToken);
                if (!removed)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "No Discord link for this user") };

                log.LogInformation("Admin {AdminID} unlinked Discord for user {UserID}", ONUserHelper.ParseUser(context.GetHttpContext())?.Id, request.UserID);

                return new() { Error = GenericErrorExtensions.CreateNoError() };
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in UnlinkOther for user {UserID}", request.UserID);
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "An internal error occurred.") };
            }
        }

        public override Task<DiscordBulkActionStartResponse> DiscordBulkActionStart(DiscordBulkActionStartRequest request, ServerCallContext context)
        {
            var user = ONUserHelper.ParseUser(context.GetHttpContext());
            if (user == null || offlineHelper.IsOffline || LinkedRoles == null || settingsReader.Current == null)
                return Task.FromResult(new DiscordBulkActionStartResponse { Progress = { bulkHelper.GetActions() } });

            log.LogInformation("Admin {AdminID} started Discord bulk action {Action}", user.Id, request.Action);

            return Task.FromResult(new DiscordBulkActionStartResponse { Progress = { bulkHelper.StartAction(request.Action, user) } });
        }

        public override Task<DiscordBulkActionCancelResponse> DiscordBulkActionCancel(DiscordBulkActionCancelRequest request, ServerCallContext context)
        {
            var user = ONUserHelper.ParseUser(context.GetHttpContext());
            if (user == null)
                return Task.FromResult(new DiscordBulkActionCancelResponse { Progress = { bulkHelper.GetActions() } });

            log.LogInformation("Admin {AdminID} canceled Discord bulk action {Action}", user.Id, request.Action);

            return Task.FromResult(new DiscordBulkActionCancelResponse { Progress = { bulkHelper.CancelAction(request.Action, user) } });
        }

        public override Task<DiscordBulkActionStatusResponse> DiscordBulkActionStatus(DiscordBulkActionStatusRequest request, ServerCallContext context)
        {
            return Task.FromResult(new DiscordBulkActionStatusResponse { Progress = { bulkHelper.GetActions() } });
        }

        private ILinkedRolesService? LinkedRoles => state.Enabled ? services.GetService<ILinkedRolesService>() : null;

        private static APIError NotConfiguredError() =>
            GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonServiceUnavailable, "Discord linked roles is not configured");

        private static APIError ToError(LinkedRolesResult result) => result.Status switch
        {
            LinkedRolesStatus.NotConfigured => NotConfiguredError(),
            LinkedRolesStatus.InvalidGrant => GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "The member revoked Discord access; the link was removed"),
            LinkedRolesStatus.RateLimited => GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonProviderUnavailable, result.Error ?? "Discord rate limit"),
            _ => GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonProviderError, result.Error ?? result.Status.ToString()),
        };

        private static DiscordLinkRecord ToRecord(DiscordLink link)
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

            return record;
        }
    }
}
