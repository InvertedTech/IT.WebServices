using IT.WebServices.Helpers;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Text.Json;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Data
{
    internal class SqlOAuthClientDataProvider : IOAuthClientDataProvider
    {
        private readonly MySQLHelper sql;
        private readonly ILogger log;

        public SqlOAuthClientDataProvider(MySQLHelper sql, ILogger<SqlOAuthClientDataProvider> log)
        {
            this.sql = sql;
            this.log = log;
        }

        public async Task Save(StoredOAuthClient client)
        {
            try
            {
                const string query = @"
                    INSERT INTO Auth_OAuthClient
                            (ClientID,  ClientName,  RedirectUris,  CreatedOnUTC,  LastUsedOnUTC)
                    VALUES (@ClientID, @ClientName, @RedirectUris, @CreatedOnUTC, @LastUsedOnUTC)
                    ON DUPLICATE KEY UPDATE
                            ClientName = @ClientName,
                            RedirectUris = @RedirectUris
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("ClientID", client.ClientID),
                    new MySqlParameter("ClientName", client.ClientName),
                    new MySqlParameter("RedirectUris", JsonSerializer.Serialize(client.RedirectUris)),
                    new MySqlParameter("CreatedOnUTC", client.CreatedOnUTC),
                    new MySqlParameter("LastUsedOnUTC", (object?)client.LastUsedOnUTC ?? DBNull.Value),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthClientDataProvider.Save");
            }
        }

        public async Task<StoredOAuthClient?> GetById(string clientId)
        {
            try
            {
                const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_OAuthClient
                    WHERE
                        ClientID = @ClientID
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("ClientID", clientId),
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                if (await rdr.ReadAsync())
                    return Read(rdr);

                return null;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthClientDataProvider.GetById");
                return null;
            }
        }

        public async Task<List<StoredOAuthClient>> GetAll()
        {
            try
            {
                const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_OAuthClient
                    ORDER BY
                        CreatedOnUTC DESC
                ";

                using var rdr = await sql.ReturnReader(query);

                var list = new List<StoredOAuthClient>();
                while (await rdr.ReadAsync())
                    list.Add(Read(rdr));

                return list;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthClientDataProvider.GetAll");
                return new();
            }
        }

        public async Task MarkUsed(string clientId)
        {
            try
            {
                const string query = @"
                    UPDATE
                        Auth_OAuthClient
                    SET
                        LastUsedOnUTC = @LastUsedOnUTC
                    WHERE
                        ClientID = @ClientID
                ";

                var parameters = new MySqlParameter[]
                {
                    new MySqlParameter("ClientID", clientId),
                    new MySqlParameter("LastUsedOnUTC", DateTime.UtcNow),
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error in SqlOAuthClientDataProvider.MarkUsed");
            }
        }

        public async Task Delete(string clientId)
        {
            try
            {
                const string query = @"
                    DELETE FROM
                        Auth_OAuthClient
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
                log.LogError(ex, "Error in SqlOAuthClientDataProvider.Delete");
            }
        }

        private static StoredOAuthClient Read(DbDataReader rdr)
        {
            return new StoredOAuthClient()
            {
                ClientID = rdr["ClientID"] as string ?? string.Empty,
                ClientName = rdr["ClientName"] as string ?? string.Empty,
                RedirectUris = JsonSerializer.Deserialize<List<string>>(rdr["RedirectUris"] as string ?? "[]") ?? new(),
                CreatedOnUTC = DateTime.SpecifyKind((DateTime)rdr["CreatedOnUTC"], DateTimeKind.Utc),
                LastUsedOnUTC = rdr["LastUsedOnUTC"] is DateTime lastUsed ? DateTime.SpecifyKind(lastUsed, DateTimeKind.Utc) : null,
            };
        }
    }
}
