using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    public interface IOAuthRefreshTokenDataProvider
    {
        Task Save(string token, StoredRefreshToken details);
        Task<StoredRefreshToken?> Take(string token);
        Task<List<StoredRefreshToken>> GetByUser(Guid userId);
        Task<bool?> IsConnectionActive(Guid connectionId);
        Task DeleteConnection(Guid userId, Guid connectionId);
        Task DeleteAllForUser(Guid userId);
        Task DeleteAllForClient(string clientId);
        Task DeleteExpired();
    }

    public class StoredRefreshToken
    {
        public Guid ConnectionID { get; set; }
        public string ClientID { get; set; } = string.Empty;
        public Guid UserID { get; set; }
        public DateTime ConnectedOnUTC { get; set; }
        public DateTime ExpiresOnUTC { get; set; }
        public DateTime LastUsedOnUTC { get; set; }
    }
}
