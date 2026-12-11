using IT.WebServices.Authentication.Services.Data;
using IT.WebServices.Fragments.Authentication;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class AgentUserPolicy
    {
        private static readonly string[] AllowedRoles = (RoleAbilities.ROLE_CAN_CREATE_CONTENT + "," + RoleAbilities.ROLE_CAN_MODERATE_COMMENT)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct()
            .ToArray();

        private readonly IUserDataProvider userProvider;

        public AgentUserPolicy(IUserDataProvider userProvider)
        {
            this.userProvider = userProvider;
        }

        public async Task<UserRecord?> GetAllowedUser(Guid userId)
        {
            if (userId == Guid.Empty)
                return null;

            var record = await userProvider.GetById(userId);
            return record != null && IsAllowed(record) ? record : null;
        }

        public static bool IsAllowed(UserRecord record)
        {
            if (record.Normal?.Public?.DisabledOnUTC != null)
                return false;

            var roles = record.Normal?.Private?.Roles;
            return roles != null && roles.Any(r => AllowedRoles.Contains(r));
        }
    }
}
