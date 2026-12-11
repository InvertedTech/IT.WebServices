using IT.WebServices.Authentication.OAuth.Helpers;
using IT.WebServices.Fragments.Generic;
using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    internal class SqlOAuthRefreshTokenDataProvider : IOAuthRefreshTokenDataProvider
    {
        private readonly MySQLHelper sql;
        private readonly ILogger log;

        public SqlOAuthRefreshTokenDataProvider(MySQLHelper sql, ILogger<SqlOAuthRefreshTokenDataProvider> log)
        {
            this.sql = sql;
            this.log = log;
        }

        public async Task Save(string token, StoredRefreshToken details)
        {
            try
            {
                const string query = @"
                    INSERT INTO Auth_OAuthRefreshToken
                            (TokenHash,  ConnectionID,  ClientID,  UserID,  ConnectedOnUTC,  ExpiresOnUTC,  LastUsedOnUTC)
                    VALUES (@TokenHash, @ConnectionID, @ClientID, @UserID, @ConnectedOnUTC, @ExpiresOnUTC, @LastUsedOnUTC)
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("TokenHash", OAuthHash.Hash(token)),
                    new MySqlParameter("ConnectionID", details.ConnectionID.ToString()),
                    new MySqlParameter("ClientID", details.ClientID),
                    new MySqlParameter("UserID", details.UserID.ToString()),
                    new MySqlParameter("ConnectedOnUTC", details.ConnectedOnUTC),
                    new MySqlParameter("ExpiresOnUTC", details.ExpiresOnUTC),
                    new MySqlParameter("LastUsedOnUTC", details.LastUsedOnUTC),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.Save");
            }
        }

        public async Task<StoredRefreshToken?> Take(string token)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        TokenHash = @TokenHash
                    RETURNING
                        *
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("TokenHash", OAuthHash.Hash(token)),
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                if (await rdr.ReadAsync())
                    return Read(rdr);

                return null;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.Take");
                return null;
            }
        }

        public async Task<List<StoredRefreshToken>> GetByUser(Guid userId)
        {
            try
            {
                const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        UserID = @UserID
                    ORDER BY
                        ConnectedOnUTC DESC
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("UserID", userId.ToString()),
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                var list = new List<StoredRefreshToken>();
                while (await rdr.ReadAsync())
                    list.Add(Read(rdr));

                return list;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.GetByUser");
                return new();
            }
        }

        public async Task<bool?> IsConnectionActive(Guid connectionId)
        {
            try
            {
                const string query = @"
                    SELECT
                        ConnectionID
                    FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        ConnectionID = @ConnectionID
                        AND ExpiresOnUTC > @Now
                    LIMIT 1
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("ConnectionID", connectionId.ToString()),
                    new MySqlParameter("Now", DateTime.UtcNow),
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                return await rdr.ReadAsync();
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.IsConnectionActive");
                return null;
            }
        }

        public async Task DeleteConnection(Guid userId, Guid connectionId)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        UserID = @UserID
                        AND ConnectionID = @ConnectionID
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("UserID", userId.ToString()),
                    new MySqlParameter("ConnectionID", connectionId.ToString()),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.DeleteConnection");
            }
        }

        public async Task DeleteAllForUser(Guid userId)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        UserID = @UserID
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("UserID", userId.ToString()),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.DeleteAllForUser");
            }
        }

        public async Task DeleteAllForClient(string clientId)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthRefreshToken
                    WHERE
                        ClientID = @ClientID
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("ClientID", clientId),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.DeleteAllForClient");
            }
        }

        public async Task DeleteExpired()
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthRefreshToken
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
                log.LogError(ex, "Error in SqlOAuthRefreshTokenDataProvider.DeleteExpired");
            }
        }

        private static StoredRefreshToken Read(DbDataReader rdr)
        {
            return new StoredRefreshToken()
            {
                ConnectionID = (rdr["ConnectionID"] as string)?.ToGuid() ?? Guid.Empty,
                ClientID = rdr["ClientID"] as string ?? string.Empty,
                UserID = (rdr["UserID"] as string)?.ToGuid() ?? Guid.Empty,
                ConnectedOnUTC = DateTime.SpecifyKind((DateTime)rdr["ConnectedOnUTC"], DateTimeKind.Utc),
                ExpiresOnUTC = DateTime.SpecifyKind((DateTime)rdr["ExpiresOnUTC"], DateTimeKind.Utc),
                LastUsedOnUTC = DateTime.SpecifyKind((DateTime)rdr["LastUsedOnUTC"], DateTimeKind.Utc),
            };
        }
    }
}
