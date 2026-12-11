using Microsoft.IdentityModel.Tokens;
using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace IT.WebServices.Authentication.Services.Helpers
{
    public static class OAuthHandoffTicket
    {
        public const string KEY_ENVIRONMENT_NAME = "OAUTH_HANDOFF_KEY";

        private const string Issuer = "microsoft-login";
        private const string Audience = "oauth-handoff";
        private const string UserIdClaim = "uid";
        private const string NonceClaim = "nonce";
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

        public static bool IsConfigured => GetKey() != null;

        public static string Create(Guid userId, string nonce)
        {
            var key = GetKey() ?? throw new InvalidOperationException($"Environment variable not found {KEY_ENVIRONMENT_NAME}");

            var handler = new JwtSecurityTokenHandler();
            var now = DateTime.UtcNow;
            var subject = new ClaimsIdentity(new[]
            {
                new Claim(UserIdClaim, userId.ToString()),
                new Claim(NonceClaim, nonce),
            });

            var token = handler.CreateJwtSecurityToken(
                Issuer,
                Audience,
                subject,
                now,
                now.Add(Lifetime),
                now,
                new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
            );

            return handler.WriteToken(token);
        }

        public static bool TryRead(string? ticket, out Guid userId, out string nonce)
        {
            userId = Guid.Empty;
            nonce = string.Empty;

            var key = GetKey();
            if (key == null || string.IsNullOrEmpty(ticket))
                return false;

            try
            {
                var handler = new JwtSecurityTokenHandler() { MapInboundClaims = false };
                var principal = handler.ValidateToken(ticket, new TokenValidationParameters()
                {
                    ValidIssuer = Issuer,
                    ValidAudience = Audience,
                    IssuerSigningKey = key,
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    ClockSkew = TimeSpan.FromSeconds(30),
                }, out _);

                nonce = principal.FindFirst(NonceClaim)?.Value ?? string.Empty;

                return Guid.TryParse(principal.FindFirst(UserIdClaim)?.Value, out userId)
                    && userId != Guid.Empty
                    && nonce.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static SymmetricSecurityKey? GetKey()
        {
            var value = Environment.GetEnvironmentVariable(KEY_ENVIRONMENT_NAME);
            if (string.IsNullOrWhiteSpace(value))
                return null;

            try
            {
                var bytes = Convert.FromBase64String(value.Trim());
                return bytes.Length >= 32 ? new SymmetricSecurityKey(bytes) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
