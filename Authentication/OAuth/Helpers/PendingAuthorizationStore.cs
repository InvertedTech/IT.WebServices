using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using System;
using System.Text.Json;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class PendingAuthorization
    {
        public string ClientId { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string RedirectUri { get; set; } = string.Empty;
        public string CodeChallenge { get; set; } = string.Empty;
        public string? State { get; set; }
        public string? Resource { get; set; }
        public string? UserId { get; set; }
        public bool AzureVerified { get; set; }
        public string? Nonce { get; set; }
    }

    public class PendingAuthorizationStore
    {
        private const string CookieName = "oauth_pending";
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

        private readonly ITimeLimitedDataProtector protector;

        public PendingAuthorizationStore(IDataProtectionProvider provider)
        {
            protector = provider.CreateProtector("IT.WebServices.OAuth.PendingAuthorization").ToTimeLimitedDataProtector();
        }

        public void Save(HttpContext context, PendingAuthorization pending)
        {
            var value = protector.Protect(JsonSerializer.Serialize(pending), Lifetime);

            context.Response.Cookies.Append(CookieName, value, new CookieOptions()
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/oauth",
                MaxAge = Lifetime,
                IsEssential = true,
            });
        }

        public PendingAuthorization? Load(HttpContext context)
        {
            var value = context.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(value))
                return null;

            try
            {
                return JsonSerializer.Deserialize<PendingAuthorization>(protector.Unprotect(value));
            }
            catch
            {
                return null;
            }
        }

        public void Clear(HttpContext context)
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions() { Path = "/oauth" });
        }
    }
}
