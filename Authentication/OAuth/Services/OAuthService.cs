using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using IT.WebServices.Authentication.OAuth.Data;
using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Authentication.Services.Data;
using IT.WebServices.Fragments;
using IT.WebServices.Fragments.Authentication.OAuth;
using IT.WebServices.Fragments.Generic;
using IT.WebServices.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Services
{
    [Authorize]
    public class OAuthService : OAuthInterface.OAuthInterfaceBase
    {
        private readonly OfflineHelper offlineHelper;
        private readonly ILogger<OAuthService> logger;
        private readonly IOAuthClientDataProvider clientProvider;
        private readonly IOAuthRefreshTokenDataProvider refreshTokenProvider;
        private readonly IUserDataProvider userProvider;
        private readonly AgentConnectionValidator connectionValidator;
        private readonly OAuthAudit audit;

        public OAuthService(OfflineHelper offlineHelper, ILogger<OAuthService> logger, IOAuthClientDataProvider clientProvider, IOAuthRefreshTokenDataProvider refreshTokenProvider, IUserDataProvider userProvider, AgentConnectionValidator connectionValidator, OAuthAudit audit)
        {
            this.offlineHelper = offlineHelper;
            this.logger = logger;
            this.clientProvider = clientProvider;
            this.refreshTokenProvider = refreshTokenProvider;
            this.userProvider = userProvider;
            this.connectionValidator = connectionValidator;
            this.audit = audit;
        }

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER)]
        public override async Task<DeleteOAuthClientResponse> DeleteOAuthClient(DeleteOAuthClientRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                if (string.IsNullOrWhiteSpace(request.ClientID))
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid ClientID") };

                var client = await clientProvider.GetById(request.ClientID);
                if (client == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "Client not found") };

                await refreshTokenProvider.DeleteAllForClient(client.ClientID);
                await clientProvider.Delete(client.ClientID);
                connectionValidator.Forget();
                await audit.ClientDeleted(ONUserHelper.ParseUser(context.GetHttpContext()), client.ClientID, client.ClientName);

                return new() { Error = GenericErrorExtensions.CreateNoError() };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in DeleteOAuthClient");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Deleting OAuth Client") };
            }
        }

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER)]
        public override async Task<ListOAuthClientsResponse> ListOAuthClients(ListOAuthClientsRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var clients = await clientProvider.GetAll();

                var ret = new ListOAuthClientsResponse() { Error = GenericErrorExtensions.CreateNoError() };
                ret.Clients.AddRange(clients.Select(ToRecord));

                return ret;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in ListOAuthClients");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Listing OAuth Clients") };
            }
        }

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER)]
        public override async Task<ListOtherAgentConnectionsResponse> ListOtherAgentConnections(ListOtherAgentConnectionsRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var userId = request.UserID.ToGuid();
                if (userId == Guid.Empty)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

                if (await userProvider.GetById(userId) == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "User not found") };

                var ret = new ListOtherAgentConnectionsResponse() { Error = GenericErrorExtensions.CreateNoError() };
                ret.Connections.AddRange(await GetConnections(userId));

                return ret;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in ListOtherAgentConnections");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Listing Agent Connections") };
            }
        }

        public override async Task<ListOwnAgentConnectionsResponse> ListOwnAgentConnections(ListOwnAgentConnectionsRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var userToken = ONUserHelper.ParseUser(context.GetHttpContext());
                if (userToken == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnauthenticated, "Not logged in") };

                var ret = new ListOwnAgentConnectionsResponse() { Error = GenericErrorExtensions.CreateNoError() };
                ret.Connections.AddRange(await GetConnections(userToken.Id));

                return ret;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in ListOwnAgentConnections");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Listing Own Agent Connections") };
            }
        }

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER)]
        public override async Task<RevokeAllOtherAgentConnectionsResponse> RevokeAllOtherAgentConnections(RevokeAllOtherAgentConnectionsRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var userId = request.UserID.ToGuid();
                if (userId == Guid.Empty)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

                if (await userProvider.GetById(userId) == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "User not found") };

                await refreshTokenProvider.DeleteAllForUser(userId);
                connectionValidator.Forget();
                await audit.ConnectionRevoked(ONUserHelper.ParseUser(context.GetHttpContext()), userId, null);

                return new() { Error = GenericErrorExtensions.CreateNoError() };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in RevokeAllOtherAgentConnections");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Revoking Agent Connections") };
            }
        }

        [Authorize(Roles = RoleAbilities.ROLE_IS_ADMIN_OR_OWNER)]
        public override async Task<RevokeOtherAgentConnectionResponse> RevokeOtherAgentConnection(RevokeOtherAgentConnectionRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var userId = request.UserID.ToGuid();
                if (userId == Guid.Empty)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid UserID") };

                var connectionId = request.ConnectionID.ToGuid();
                if (connectionId == Guid.Empty)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid ConnectionID") };

                if (!await HasConnection(userId, connectionId))
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "Connection not found") };

                await refreshTokenProvider.DeleteConnection(userId, connectionId);
                connectionValidator.Forget();
                await audit.ConnectionRevoked(ONUserHelper.ParseUser(context.GetHttpContext()), userId, connectionId);

                return new() { Error = GenericErrorExtensions.CreateNoError() };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in RevokeOtherAgentConnection");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Revoking Agent Connection") };
            }
        }

        public override async Task<RevokeOwnAgentConnectionResponse> RevokeOwnAgentConnection(RevokeOwnAgentConnectionRequest request, ServerCallContext context)
        {
            if (offlineHelper.IsOffline)
                return new() { Error = GenericErrorExtensions.CreateOfflineError() };

            try
            {
                var userToken = ONUserHelper.ParseUser(context.GetHttpContext());
                if (userToken == null)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnauthenticated, "Not logged in") };

                var connectionId = request.ConnectionID.ToGuid();
                if (connectionId == Guid.Empty)
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonInvalidRequest, "Invalid ConnectionID") };

                if (!await HasConnection(userToken.Id, connectionId))
                    return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonNotFound, "Connection not found") };

                await refreshTokenProvider.DeleteConnection(userToken.Id, connectionId);
                connectionValidator.Forget();
                await audit.ConnectionRevoked(userToken, userToken.Id, connectionId);

                return new() { Error = GenericErrorExtensions.CreateNoError() };
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in RevokeOwnAgentConnection");
                return new() { Error = GenericErrorExtensions.CreateError(APIErrorReason.ErrorReasonUnknown, "Error While Revoking Own Agent Connection") };
            }
        }

        private async Task<List<AgentConnectionRecord>> GetConnections(Guid userId)
        {
            var now = DateTime.UtcNow;
            var tokens = await refreshTokenProvider.GetByUser(userId);
            var clients = (await clientProvider.GetAll()).ToDictionary(c => c.ClientID);

            return tokens
                .Where(t => t.ExpiresOnUTC > now)
                .Select(t => new AgentConnectionRecord()
                {
                    ConnectionID = t.ConnectionID.ToString(),
                    ClientID = t.ClientID,
                    ClientName = clients.TryGetValue(t.ClientID, out var client) ? client.ClientName : string.Empty,
                    ConnectedOnUTC = Timestamp.FromDateTime(t.ConnectedOnUTC),
                    LastUsedOnUTC = Timestamp.FromDateTime(t.LastUsedOnUTC),
                })
                .ToList();
        }

        private async Task<bool> HasConnection(Guid userId, Guid connectionId)
        {
            var tokens = await refreshTokenProvider.GetByUser(userId);
            return tokens.Any(t => t.ConnectionID == connectionId);
        }

        private static OAuthClientRecord ToRecord(StoredOAuthClient client)
        {
            var record = new OAuthClientRecord()
            {
                ClientID = client.ClientID,
                ClientName = client.ClientName,
                CreatedOnUTC = Timestamp.FromDateTime(client.CreatedOnUTC),
            };

            record.RedirectUris.AddRange(client.RedirectUris);

            if (client.LastUsedOnUTC.HasValue)
                record.LastUsedOnUTC = Timestamp.FromDateTime(client.LastUsedOnUTC.Value);

            return record;
        }
    }
}
