using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Fragments.Generic;
using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using System;
using System.Data.Common;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    internal class SqlOAuthCodeDataProvider : IOAuthCodeDataProvider
    {
        private readonly MySQLHelper sql;
        private readonly ILogger log;

        public SqlOAuthCodeDataProvider(MySQLHelper sql, ILogger<SqlOAuthCodeDataProvider> log)
        {
            this.sql = sql;
            this.log = log;
        }

        public async Task Save(string code, StoredOAuthCode details)
        {
            try
            {
                const string query = @"
                    INSERT INTO Auth_OAuthCode
                            (CodeHash,  ClientID,  UserID,  RedirectUri,  CodeChallenge,  ExpiresOnUTC,  CreatedOnUTC)
                    VALUES (@CodeHash, @ClientID, @UserID, @RedirectUri, @CodeChallenge, @ExpiresOnUTC, @CreatedOnUTC)
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("CodeHash", OAuthHash.Hash(code)),
                    new MySqlParameter("ClientID", details.ClientID),
                    new MySqlParameter("UserID", details.UserID.ToString()),
                    new MySqlParameter("RedirectUri", details.RedirectUri),
                    new MySqlParameter("CodeChallenge", details.CodeChallenge),
                    new MySqlParameter("ExpiresOnUTC", details.ExpiresOnUTC),
                    new MySqlParameter("CreatedOnUTC", DateTime.UtcNow),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthCodeDataProvider.Save");
            }
        }

        public async Task<StoredOAuthCode?> Take(string code)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthCode
                    WHERE
                        CodeHash = @CodeHash
                    RETURNING
                        *
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("CodeHash", OAuthHash.Hash(code)),
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                if (await rdr.ReadAsync())
                    return Read(rdr);

                return null;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthCodeDataProvider.Take");
                return null;
            }
        }

        public async Task DeleteExpired()
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthCode
                    WHERE
                        ExpiresOnUTC < @Now
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("Now", DateTime.UtcNow),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthCodeDataProvider.DeleteExpired");
            }
        }

        private static StoredOAuthCode Read(DbDataReader rdr)
        {
            return new StoredOAuthCode()
            {
                ClientID = rdr["ClientID"] as string ?? string.Empty,
                UserID = (rdr["UserID"] as string)?.ToGuid() ?? Guid.Empty,
                RedirectUri = rdr["RedirectUri"] as string ?? string.Empty,
                CodeChallenge = rdr["CodeChallenge"] as string ?? string.Empty,
                ExpiresOnUTC = DateTime.SpecifyKind((DateTime)rdr["ExpiresOnUTC"], DateTimeKind.Utc),
                CreatedOnUTC = DateTime.SpecifyKind((DateTime)rdr["CreatedOnUTC"], DateTimeKind.Utc),
            };
        }
    }
}
