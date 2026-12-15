using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using Microsoft.AspNetCore.WebUtilities;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IT.WebServices.Authentication.Services.Discord.Helpers
{
    public record LinkState(string UserId, string State, DateTime ExpiresOnUTC);

    // Carries the link state from /link to /callback in a short-lived encrypted cookie.
    // The key is derived from TokenEncryptionKey under its own label, so it is never the token key.
    public class LinkStateStore
    {
        public const string CookieName = "discord_link";
        public const string CookiePath = "/api/discord";
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

        private const int NonceSize = 12;
        private const int TagSize = 16;
        private const int KeySize = 32;
        private static readonly byte[] KeyLabel = Encoding.UTF8.GetBytes("IT.WebServices.Discord.LinkState.v1");

        private readonly byte[] key;

        public LinkStateStore(LinkedRolesSettings settings)
        {
            // TokenProtector has already checked the key's format at startup.
            var master = Convert.FromBase64String(settings.TokenEncryptionKey);
            key = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, KeySize, info: KeyLabel);
        }

        // Makes a state, stores it with the user in the cookie, and returns it for the authorize URL.
        public string Begin(HttpContext context, string userId)
        {
            var state = new LinkState(userId, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)), DateTime.UtcNow.Add(Lifetime));

            context.Response.Cookies.Append(CookieName, Seal(state), new CookieOptions()
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                // Lax so the cookie comes back on Discord's top-level redirect to the callback.
                SameSite = SameSiteMode.Lax,
                Path = CookiePath,
                MaxAge = Lifetime,
                IsEssential = true,
            });

            return state.State;
        }

        // Null when the cookie is missing, altered or expired.
        public LinkState? Load(HttpContext context)
        {
            var value = context.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(value))
                return null;

            var state = Open(value);
            return state == null || state.ExpiresOnUTC < DateTime.UtcNow ? null : state;
        }

        public void Clear(HttpContext context)
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions() { Path = CookiePath });
        }

        public static bool StatesMatch(string? expected, string? actual)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual))
                return false;

            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
        }

        private string Seal(LinkState state)
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(state);
            var sealedBytes = new byte[NonceSize + TagSize + plain.Length];

            var nonce = sealedBytes.AsSpan(0, NonceSize);
            var tag = sealedBytes.AsSpan(NonceSize, TagSize);
            var cipher = sealedBytes.AsSpan(NonceSize + TagSize);

            RandomNumberGenerator.Fill(nonce);

            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag);

            return WebEncoders.Base64UrlEncode(sealedBytes);
        }

        private LinkState? Open(string value)
        {
            try
            {
                var sealedBytes = WebEncoders.Base64UrlDecode(value);
                if (sealedBytes.Length <= NonceSize + TagSize)
                    return null;

                var nonce = sealedBytes.AsSpan(0, NonceSize);
                var tag = sealedBytes.AsSpan(NonceSize, TagSize);
                var cipher = sealedBytes.AsSpan(NonceSize + TagSize);
                var plain = new byte[cipher.Length];

                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain);

                return JsonSerializer.Deserialize<LinkState>(plain);
            }
            catch
            {
                return null;
            }
        }
    }
}
