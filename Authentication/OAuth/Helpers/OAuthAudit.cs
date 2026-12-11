using IT.WebServices.AuditLog;
using IT.WebServices.Fragments.AuditLog;
using IT.WebServices.Fragments.Authentication;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class OAuthAudit
    {
        private const string ContextName = "Authentication.OAuth";

        private readonly IAuditLogService auditLog;

        public OAuthAudit(IAuditLogService auditLog)
        {
            this.auditLog = auditLog;
        }

        public Task SignedIn(UserRecord user, string clientId, string clientName, string method, string ip)
        {
            return Log(ActionType.ActionAgentSignedIn, $"Signed in to connect {clientName}", ToActor(user, clientId),
                new() { Client(clientId, clientName) },
                new() { ["method"] = method, ["ip"] = ip, ["success"] = "true" });
        }

        public Task SignInFailed(string login, string clientId, string clientName, string reason, string ip)
        {
            return Log(ActionType.ActionAgentSignInFailed, $"Failed sign-in to connect {clientName}", new AuditActor() { UserName = login, AgentClientID = clientId },
                new() { Client(clientId, clientName) },
                new() { ["reason"] = reason, ["ip"] = ip, ["success"] = "false" });
        }

        public Task TokenIssued(UserRecord user, string clientId, Guid connectionId, string grantType)
        {
            return Log(ActionType.ActionAgentTokenIssued, grantType == "refresh_token" ? "Agent token refreshed" : "Agent connected", ToActor(user, clientId),
                new() { Client(clientId, null), Connection(connectionId) },
                new() { ["grant_type"] = grantType, ["resource_type"] = "agent_connection", ["resource_id"] = connectionId.ToString() });
        }

        public Task ClientRegistered(string clientId, string clientName, string how, IEnumerable<string> redirectUris, string ip)
        {
            return Log(ActionType.ActionAgentClientRegistered, $"Agent client registered: {clientName}", new AuditActor() { AgentClientID = clientId },
                new() { Client(clientId, clientName) },
                new() { ["how"] = how, ["redirect_uris"] = string.Join(" ", redirectUris), ["ip"] = ip, ["resource_type"] = "agent_client", ["resource_id"] = clientId });
        }

        public Task ClientDeleted(ONUser? actor, string clientId, string clientName)
        {
            return Log(ActionType.ActionAgentClientDeleted, $"Agent client deleted: {clientName}", actor?.ToAuditActor() ?? new AuditActor(),
                new() { Client(clientId, clientName) },
                new() { ["resource_type"] = "agent_client", ["resource_id"] = clientId });
        }

        public Task ConnectionRevoked(ONUser? actor, Guid userId, Guid? connectionId)
        {
            var targets = new List<AuditTarget>() { new AuditTarget() { Type = TargetType.TargetUser, TargetID = userId.ToString() } };
            if (connectionId != null)
                targets.Add(Connection(connectionId.Value));

            return Log(ActionType.ActionAgentConnectionRevoked, connectionId == null ? "All agent connections revoked" : "Agent connection revoked", actor?.ToAuditActor() ?? new AuditActor(),
                targets,
                new() { ["resource_type"] = "agent_connection", ["resource_id"] = connectionId?.ToString() ?? "all" });
        }

        private Task Log(ActionType action, string summary, AuditActor actor, List<AuditTarget> targets, Dictionary<string, string> metadata)
        {
            var entry = new AuditLogEntry()
            {
                Action = action,
                Summary = summary,
                ContextName = ContextName,
                Actor = actor,
            };

            entry.Targets.AddRange(targets);
            entry.Metadata.Add(metadata);

            return auditLog.TryLogEvent(entry);
        }

        private static AuditActor ToActor(UserRecord user, string clientId)
        {
            return new AuditActor()
            {
                UserID = user.Normal.Public.UserID,
                UserName = user.Normal.Public.Data.UserName,
                DisplayName = user.Normal.Public.Data.DisplayName,
                AgentClientID = clientId,
            };
        }

        private static AuditTarget Client(string clientId, string? clientName)
        {
            return new AuditTarget() { Type = TargetType.TargetAgentClient, TargetID = clientId, DisplayName = clientName ?? "" };
        }

        private static AuditTarget Connection(Guid connectionId)
        {
            return new AuditTarget() { Type = TargetType.TargetAgentConnection, TargetID = connectionId.ToString() };
        }
    }
}
