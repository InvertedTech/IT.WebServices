using CryptSharp.Core;
using Google.Authenticator;
using Google.Protobuf;
using IT.WebServices.Authentication.Services.Data;
using IT.WebServices.Fragments.Authentication;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.Services.Helpers
{
    public class CredentialHelper
    {
        private readonly IUserDataProvider dataProvider;

        public CredentialHelper(IUserDataProvider dataProvider)
        {
            this.dataProvider = dataProvider;
        }

        public async Task<UserRecord?> FindUser(string login)
        {
            if (string.IsNullOrWhiteSpace(login))
                return null;

            return await dataProvider.GetByLogin(login) ?? await dataProvider.GetByEmail(login);
        }

        public async Task<bool> IsPasswordCorrect(string password, UserRecord user)
        {
            var hash = ComputeSaltedHash(password, user.Server.PasswordSalt.Span);
            if (CryptographicOperations.FixedTimeEquals(user.Server.PasswordHash.Span, hash))
                return true;

            if (string.IsNullOrEmpty(user.Server.OldPasswordAlgorithm) || string.IsNullOrEmpty(user.Server.OldPassword))
                return false;

            if (user.Server.OldPasswordAlgorithm == "Wordpress")
            {
                if (!Crypter.CheckPassword(password, user.Server.OldPassword))
                    return false;

                byte[] salt = RandomNumberGenerator.GetBytes(16);
                user.Server.PasswordSalt = ByteString.CopyFrom(salt);
                user.Server.PasswordHash = ByteString.CopyFrom(ComputeSaltedHash(password, salt));

                user.Normal.Public.ModifiedOnUTC = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTime(DateTime.UtcNow);
                user.Normal.Private.ModifiedBy = user.Normal.Public.UserID;

                await dataProvider.Save(user);

                return true;
            }

            return false;
        }

        public static bool HasTotp(UserRecord user)
        {
            return (user.Server?.TOTPDevices ?? []).Any(d => d.IsValid);
        }

        public bool ValidateTotp(IEnumerable<TOTPDevice> devices, string code)
        {
            var validDevices = devices.Where(d => d.IsValid).ToArray();

            // If there are no TOTP Devices then don't require one
            if (!validDevices.Any())
                return true;

            code = code?.Trim() ?? "";

            foreach (var device in validDevices)
                if (IsValidTotp(device, code))
                    return true;

            return false;
        }

        public bool IsValidTotp(TOTPDevice device, string code)
        {
            TwoFactorAuthenticator tfa = new TwoFactorAuthenticator();
            return tfa.ValidateTwoFactorPIN(device.Key.ToByteArray(), code);
        }

        public static byte[] ComputeSaltedHash(string plainText, ReadOnlySpan<byte> salt)
        {
            return ComputeSaltedHash(Encoding.UTF8.GetBytes(plainText), salt);
        }

        public static byte[] ComputeSaltedHash(ReadOnlySpan<byte> plainText, ReadOnlySpan<byte> salt)
        {
            byte[] plainTextWithSaltBytes = new byte[plainText.Length + salt.Length];

            plainText.CopyTo(plainTextWithSaltBytes.AsSpan());
            salt.CopyTo(plainTextWithSaltBytes.AsSpan(plainText.Length));

            return SHA256.HashData(plainTextWithSaltBytes);
        }
    }
}
