using System;
using System.Security.Cryptography;
using System.Text;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public static class OAuthHash
    {
        public static string Hash(string value)
        {
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }
    }
}
