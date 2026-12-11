using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication
{
    public interface IAgentConnectionValidator
    {
        Task<bool> IsActive(Guid connectionId);
    }

    public static class AgentTokenClaims
    {
        public const string ConnectionIdType = "agent_cid";
        public const string ClientIdType = "agent_client";

        public static List<Claim> Create(Guid connectionId, string clientId)
        {
            return new List<Claim>()
            {
                new Claim(ConnectionIdType, connectionId.ToString()),
                new Claim(ClientIdType, clientId),
            };
        }

        public static List<Claim> Carry(ONUser user)
        {
            return user.ExtraClaims
                .Where(c => c.Type == ConnectionIdType || c.Type == ClientIdType)
                .Select(c => new Claim(c.Type, c.Value))
                .ToList();
        }

        public static async Task ValidateConnection(TokenValidatedContext context)
        {
            var value = context.Principal?.FindFirst(ConnectionIdType)?.Value;
            if (value == null)
                return;

            var validator = context.HttpContext.RequestServices.GetService<IAgentConnectionValidator>();

            if (!Guid.TryParse(value, out var connectionId) || validator == null || !await validator.IsActive(connectionId))
                context.Fail("This agent connection has been revoked.");
        }
    }
}
