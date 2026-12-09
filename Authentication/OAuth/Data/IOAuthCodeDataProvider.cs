using System;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    public interface IOAuthCodeDataProvider
    {
        Task Save(string code, StoredOAuthCode details);
        Task<StoredOAuthCode?> Take(string code);
        Task DeleteExpired();
    }

    public class StoredOAuthCode
    {
        public string ClientID { get; set; } = string.Empty;
        public Guid UserID { get; set; }
        public string RedirectUri { get; set; } = string.Empty;
        public string CodeChallenge { get; set; } = string.Empty;
        public DateTime ExpiresOnUTC { get; set; }
        public DateTime CreatedOnUTC { get; set; }
    }
}
