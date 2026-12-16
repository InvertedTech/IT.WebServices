using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Helpers;
using MySql.Data.MySqlClient;
using System.Data.Common;

namespace IT.WebServices.Authentication.Services.Discord.Data
{
    public class SqlLinkedRolesProvider : ILinkedRolesProvider
    {
        private readonly MySQLHelper sql;
        private readonly ILogger log;
        
        public SqlLinkedRolesProvider(MySQLHelper sql, ILogger<SqlLinkedRolesProvider> log)
        {
            this.sql = sql;
            this.log = log;
        }

        public async Task Delete(DiscordLink link, CancellationToken cancel = default)
        {
            try
            {
                const string query = @"
                    DELETE FROM 
                        Auth_DiscordLink
                    WHERE
                        UserID = @UserID
                ";

                var parameters = new MySqlParameter[]
                {
                    new("UserID", link.UserID)
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error deleting DiscordLink for UserID {UserID}", link.UserID);
                throw;
            }
        }

        public async Task<List<DiscordLink>> GetAll(CancellationToken cancel = default)
        {
            const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_DiscordLink
                    ORDER BY
                        LinkedOnUTC DESC
                ";

            using var rdr = await sql.ReturnReader(query);
            var list = new List<DiscordLink>();
            while (await rdr.ReadAsync())
                list.Add(Read(rdr));

            return list;
        }

        public async Task<DiscordLink?> GetByDiscordUserID(string discordUserID, CancellationToken cancel = default)
        {
            try
            {
                const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_DiscordLink
                    WHERE
                        DiscordUserID = @DiscordUserID
                ";

                var parameters = new MySqlParameter[]
                {
                    new("DiscordUserID", discordUserID)
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                if (await rdr.ReadAsync())
                    return Read(rdr);

                return null;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error getting DiscordLink for DiscordUserID {DiscordUserID}", discordUserID);
                throw;
            }
        }

        public async Task<DiscordLink?> GetByUserID(string userID, CancellationToken cancel = default)
        {
            try
            {
                const string query = @"
                    SELECT
                        *
                    FROM
                        Auth_DiscordLink
                    WHERE
                        UserID = @UserID
                ";

                var parameters = new MySqlParameter[]
                {
                    new("UserID", userID)
                };

                using var rdr = await sql.ReturnReader(query, parameters);

                if (await rdr.ReadAsync())
                    return Read(rdr);

                return null;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error getting DiscordLink for UserID {UserID}", userID);
                throw;
            }
        }

        public async Task Save(DiscordLink link, CancellationToken cancel = default)
        {
            try
            {
                const string query = @"
                    INSERT INTO Auth_DiscordLink
                        (UserID, DiscordUserID, DiscordUserName, LinkedOnUTC, AccessTokenEnc, RefreshTokenEnc, TokenExpiresOnUTC, PushedTier, PushedOnUTC, PushedMemberSince, LastError)
                    VALUES
                        (@UserID, @DiscordUserID, @DiscordUserName, @LinkedOnUTC, @AccessTokenEnc, @RefreshTokenEnc, @TokenExpiresOnUTC, @PushedTier, @PushedOnUTC, @PushedMemberSince, @LastError)
                    ON DUPLICATE KEY UPDATE
                        DiscordUserID = VALUES(DiscordUserID),
                        DiscordUserName = VALUES(DiscordUserName),
                        LinkedOnUTC = VALUES(LinkedOnUTC),
                        AccessTokenEnc = VALUES(AccessTokenEnc),
                        RefreshTokenEnc = VALUES(RefreshTokenEnc),
                        TokenExpiresOnUTC = VALUES(TokenExpiresOnUTC),
                        PushedTier = VALUES(PushedTier),
                        PushedOnUTC = VALUES(PushedOnUTC),
                        PushedMemberSince = VALUES(PushedMemberSince),
                        LastError = VALUES(LastError)";

                var parameters = new MySqlParameter[]
                {
                    new("UserID", link.UserID),
                    new("DiscordUserID", link.DiscordUserID),
                    new("DiscordUserName", link.DiscordUserName ?? (object)DBNull.Value),
                    new("LinkedOnUTC", link.LinkedOnUTC),
                    new("AccessTokenEnc", link.AccessTokenEnc),
                    new("RefreshTokenEnc", link.RefreshTokenEnc),
                    new("TokenExpiresOnUTC", link.TokenExpiresOnUTC),
                    new("PushedTier", link.PushedTier ?? (object)DBNull.Value),
                    new("PushedOnUTC", link.PushedOnUTC ?? (object)DBNull.Value),
                    new("PushedMemberSince", link.PushedMemberSince ?? (object)DBNull.Value),
                    new("LastError", Truncate(link.LastError, 500) ?? (object)DBNull.Value)
                };

                await sql.RunCmd(query, parameters);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Error saving DiscordLink for UserID {UserID}", link.UserID);
                throw;
            }
        }

        private static DiscordLink Read(DbDataReader rdr)
        {
            return new DiscordLink
            {
                UserID = rdr["UserID"] as string ?? "",
                DiscordUserID = rdr["DiscordUserID"] as string ?? "",
                DiscordUserName = rdr["DiscordUserName"] as string,
                LinkedOnUTC = Utc(rdr["LinkedOnUTC"]) ?? DateTime.MinValue,
                AccessTokenEnc = rdr["AccessTokenEnc"] as byte[] ?? [],
                RefreshTokenEnc = rdr["RefreshTokenEnc"] as byte[] ?? [],
                TokenExpiresOnUTC = Utc(rdr["TokenExpiresOnUTC"]) ?? DateTime.MinValue,
                PushedTier = rdr["PushedTier"] is DBNull ? null : Convert.ToUInt16(rdr["PushedTier"]),
                PushedOnUTC = Utc(rdr["PushedOnUTC"]),
                PushedMemberSince = Utc(rdr["PushedMemberSince"]),
                LastError = rdr["LastError"] as string
            };
        }
        
        private static string? Truncate(string? value, int max)
        {
            return value != null && value.Length > max ? value[..max] : value;
        }

        private static DateTime? Utc(object value)
        {
            return value is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
        }
    }
}
