using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    public interface IOAuthClientDataProvider
    {
        Task Save(StoredOAuthClient client);
        Task<StoredOAuthClient?> GetById(string clientId);
        Task<List<StoredOAuthClient>> GetAll();
        Task MarkUsed(string clientId);
        Task Delete(string clientId);
    }

    public class StoredOAuthClient
    {
        public string ClientID { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public List<string> RedirectUris { get; set; } = new();
        public DateTime CreatedOnUTC { get; set; }
        public DateTime? LastUsedOnUTC { get; set; }
    }
}
