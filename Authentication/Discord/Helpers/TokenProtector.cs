using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using System.Security.Cryptography;
using System.Text;

namespace IT.WebServices.Authentication.Services.Discord.Helpers
{
    // Encrypts Discord tokens for Auth_DiscordLink with AES-256-GCM.
    // Key: base64 of 32 random bytes in Auth:Discord:TokenEncryptionKey.
    // Changing or losing the key makes every stored token unreadable, so everyone links again.
    // Stored layout: 12-byte nonce, 16-byte tag, then the ciphertext.
    public class TokenProtector
    {
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private const int KeySize = 32;

        private readonly byte[] key;

        public TokenProtector(DiscordAuthSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.TokenEncryptionKey))
                throw new InvalidOperationException("Auth:Discord:TokenEncryptionKey is not set");

            try
            {
                key = Convert.FromBase64String(settings.TokenEncryptionKey);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException("Auth:Discord:TokenEncryptionKey is not valid base64");
            }

            if (key.Length != KeySize)
                throw new InvalidOperationException("Auth:Discord:TokenEncryptionKey must be the base64 of 32 bytes");
        }

        public byte[] Protect(string token)
        {
            ArgumentException.ThrowIfNullOrEmpty(token);

            var plain = Encoding.UTF8.GetBytes(token);
            var stored = new byte[NonceSize + TagSize + plain.Length];

            var nonce = stored.AsSpan(0, NonceSize);
            var tag = stored.AsSpan(NonceSize, TagSize);
            var cipher = stored.AsSpan(NonceSize + TagSize);

            // A fresh nonce every time: the same token never encrypts to the same bytes twice.
            RandomNumberGenerator.Fill(nonce);

            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag);

            return stored;
        }

        // Throws CryptographicException when the bytes were altered or the key changed;
        // treat that as "this member has to link again".
        public string Unprotect(byte[] stored)
        {
            if (stored.Length <= NonceSize + TagSize)
                throw new CryptographicException("Stored Discord token is too short to be valid");

            var nonce = stored.AsSpan(0, NonceSize);
            var tag = stored.AsSpan(NonceSize, TagSize);
            var cipher = stored.AsSpan(NonceSize + TagSize);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);

            return Encoding.UTF8.GetString(plain);
        }

        // Makes a new value for Auth:Discord:TokenEncryptionKey.
        public static string GenerateKey()
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeySize));
        }
    }
}
