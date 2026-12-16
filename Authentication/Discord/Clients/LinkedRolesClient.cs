using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace IT.WebServices.Authentication.Services.Discord.Clients
{
    public class LinkedRolesClient
    {
        private const string ApiBase = "https://discord.com/api/v10";
        private const string AuthorizeBase = "https://discord.com/oauth2/authorize";
        private const string Scopes = "identify role_connections.write";

        private readonly HttpClient http;
        private readonly DiscordSettingsReader reader;

        public static readonly MetadataField TierField = new(2, "tier", "Subscription", "Monthly subscription is at least this many dollars");
        public static readonly MetadataField MemberSinceField = new(5, "member_since", "Member since", "Continuous membership started at least this many days ago");
        public static readonly MetadataField[] AllFields = [TierField, MemberSinceField];

        public LinkedRolesClient(HttpClient http, DiscordSettingsReader reader)
        {
            this.http = http;
            this.reader = reader;
        }

        // Callers check DiscordSettingsReader.Current first; this only guards against a race with the admin panel.
        private LinkedRolesSettings settings => reader.Current ?? throw new InvalidOperationException("Discord linked roles is not configured");

        public Task<LinkedRolesResult> RegisterMetadata(IEnumerable<MetadataField> fields, CancellationToken cancel = default)
        {
            var body = fields.Select(
                    f => new
                    {
                        type = f.Type,
                        key = f.Key,
                        name = f.Name,
                        description = f.Description
                    }
                );

            var req = new HttpRequestMessage(HttpMethod.Put, $"{ApiBase}/applications/{settings.ClientId}/role-connections/metadata")
            {
                Content = JsonContent.Create(body),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bot", settings.BotToken);
            return SendAsync(req, cancel);
        }

        public string BuildAuthorizeUrl(string state) =>
            AuthorizeBase
            + "?client_id=" + Uri.EscapeDataString(settings.ClientId)
            + "&response_type=code"
            + "&redirect_uri=" + Uri.EscapeDataString(settings.RedirectUri)
            + "&scope=" + Uri.EscapeDataString(Scopes)
            + "&state=" + Uri.EscapeDataString(state)
            + "&prompt=consent";

        public Task<LinkedRolesResult<LinkedRolesTokens>> ExchangeCode(string code, CancellationToken cancel = default) =>
            TokenRequest(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = settings.RedirectUri,
            }, cancel);

        public Task<LinkedRolesResult<LinkedRolesTokens>> Refresh(string refreshToken, CancellationToken cancel = default) =>
            TokenRequest(new()
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
            }, cancel);

        public Task<LinkedRolesResult> Revoke(string refreshToken, CancellationToken cancel = default) =>
            SendAsync(new HttpRequestMessage(HttpMethod.Post, ApiBase + "/oauth2/token/revoke")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = settings.ClientId,
                    ["client_secret"] = settings.ClientSecret,
                    ["token"] = refreshToken,
                    ["token_type_hint"] = "refresh_token",
                }),
            }, cancel);

        public async Task<LinkedRolesResult<DiscordUser>> GetCurrentUser(string accessToken, CancellationToken cancel = default)
        {
            var req = Bearer(new HttpRequestMessage(HttpMethod.Get, ApiBase + "/users/@me"), accessToken);
            var (status, body, error) = await Raw(req, cancel);
            if (status != LinkedRolesStatus.Ok)
                return new(status, null, error);

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (!root.TryGetProperty("id", out var id) || id.GetString() is not { Length: > 0 } discordId)
                return new(LinkedRolesStatus.Failed, null, "No id in /users/@me");

            var userName = root.TryGetProperty("username", out var name) ? name.GetString() ?? "" : "";
            return new(LinkedRolesStatus.Ok, new DiscordUser(discordId, userName));
        }

        public Task<LinkedRolesResult> PushMetadata(string accessToken, string platformUserName, IDictionary<string, string> metadata, CancellationToken cancel = default)
        {
            var req = Bearer(new HttpRequestMessage(HttpMethod.Put, RoleConnectionUrl), accessToken);
            req.Content = JsonContent.Create(new
            {
                platform_name = settings.PlatformName,
                platform_username = platformUserName,
                metadata,
            });
            return SendAsync(req, cancel);
        }

        public Task<LinkedRolesResult> PushTier(string accessToken, string platformUserName, int tier, DateTime? memberSince, CancellationToken cancel = default)
        {
            var metadata = new Dictionary<string, string> { [TierField.Key] = tier.ToString() };
            if (memberSince != null)
                metadata[MemberSinceField.Key] = DateTime.SpecifyKind(memberSince.Value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ");

            return PushMetadata(accessToken, platformUserName, metadata, cancel);
        }

        public Task<LinkedRolesResult> ClearRoleConnection(string accessToken, CancellationToken cancel = default) =>
            SendAsync(Bearer(new HttpRequestMessage(HttpMethod.Delete, RoleConnectionUrl), accessToken), cancel);

        private string RoleConnectionUrl => $"{ApiBase}/users/@me/applications/{settings.ClientId}/role-connection";

        private async Task<LinkedRolesResult> SendAsync(
            HttpRequestMessage req,
            CancellationToken cancellationToken = default)
        {
            var (status, _, error) = await Raw(req, cancellationToken);
            return new(status, error);
        }

        private async Task<(LinkedRolesStatus Status, string Body, string? Error)> Raw(
            HttpRequestMessage req,
            CancellationToken cancel)
        {
            try
            {
                using (req)
                using (var res = await http.SendAsync(req, cancel))
                {
                    var body = await res.Content.ReadAsStringAsync(cancel);
                    if (res.IsSuccessStatusCode)
                        return (LinkedRolesStatus.Ok, body, null);

                    var status = res.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => LinkedRolesStatus.Unauthorized,
                        HttpStatusCode.TooManyRequests => LinkedRolesStatus.RateLimited,
                        HttpStatusCode.BadRequest when body.Contains("\"invalid_grant\"") => LinkedRolesStatus.InvalidGrant,
                        _ => LinkedRolesStatus.Failed
                    };

                    return (status, "", $"{(int)res.StatusCode} {body[..Math.Min(body.Length, 200)]}");
                }
            }
            catch (HttpRequestException ex)
            {
                return (LinkedRolesStatus.Failed, "", ex.Message);
            }
        }

        private static HttpRequestMessage Bearer(HttpRequestMessage req, string accessToken)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return req;
        }

        private async Task<LinkedRolesResult<LinkedRolesTokens>> TokenRequest(Dictionary<string, string> form, CancellationToken cancel)
        {
            form["client_id"] = settings.ClientId;
            form["client_secret"] = settings.ClientSecret;
            var asked = DateTime.UtcNow; // before the call, so the stored expiry is never late

            var (status, body, error) = await Raw(new HttpRequestMessage(HttpMethod.Post, ApiBase + "/oauth2/token") { Content = new FormUrlEncodedContent(form) }, cancel);
            if (status != LinkedRolesStatus.Ok)
                return new(status, null, error);

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var access = root.TryGetProperty("access_token", out var a) ? a.GetString() ?? "" : "";
            var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : "";
            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 0;

            return access == "" || refresh == "" || seconds <= 0
                ? new(LinkedRolesStatus.Failed, null, "Incomplete token reply")
                : new(LinkedRolesStatus.Ok, new LinkedRolesTokens(access, refresh, asked.AddSeconds(seconds)));
        }
    }
}
