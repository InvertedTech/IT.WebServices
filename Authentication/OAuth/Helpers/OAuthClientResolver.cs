using IT.WebServices.Authentication.OAuth.Data;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class OAuthClientResolver
    {
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(1);
        private static readonly HttpClient Http = SafeHttp.Create(TimeSpan.FromSeconds(5), 64 * 1024);

        private readonly IOAuthClientDataProvider clientProvider;
        private readonly ILogger<OAuthClientResolver> logger;
        private readonly OAuthAudit audit;
        private readonly ConcurrentDictionary<string, (StoredOAuthClient Client, DateTime ExpiresOnUTC)> cache = new();

        public OAuthClientResolver(IOAuthClientDataProvider clientProvider, ILogger<OAuthClientResolver> logger, OAuthAudit audit)
        {
            this.clientProvider = clientProvider;
            this.logger = logger;
            this.audit = audit;
        }

        public static bool IsMetadataDocumentUrl(string clientId)
        {
            return Uri.TryCreate(clientId, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.AbsolutePath != "/"
                && string.IsNullOrEmpty(uri.Fragment);
        }

        public async Task<StoredOAuthClient?> Resolve(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId))
                return null;

            if (!IsMetadataDocumentUrl(clientId))
            {
                var registered = await clientProvider.GetById(clientId);
                if (registered == null)
                    logger.LogWarning("OAuth client {ClientId} is not registered", clientId);

                return registered;
            }

            if (cache.TryGetValue(clientId, out var cached) && cached.ExpiresOnUTC > DateTime.UtcNow)
                return cached.Client;

            var client = await FetchMetadataDocument(clientId);
            if (client == null)
                return null;

            var isNew = await clientProvider.GetById(clientId) == null;

            await clientProvider.Save(client);
            cache[clientId] = (client, DateTime.UtcNow.Add(CacheLifetime));

            if (isNew)
                await audit.ClientRegistered(client.ClientID, client.ClientName, "metadata_document", client.RedirectUris, string.Empty);

            return client;
        }

        private static bool SupportsPublicClient(JsonElement root)
        {
            if (!root.TryGetProperty("token_endpoint_auth_method", out var method) || method.GetString() == "none")
                return true;

            return root.TryGetProperty("token_endpoint_auth_methods_supported", out var supported)
                && supported.ValueKind == JsonValueKind.Array
                && supported.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && m.GetString() == "none");
        }

        private async Task<StoredOAuthClient?> FetchMetadataDocument(string clientId)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, clientId);
                request.Headers.Accept.ParseAdd("application/json");
                request.Headers.UserAgent.ParseAdd("IT.WebServices-OAuth/1.0");

                using var response = await Http.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} returned HTTP {StatusCode}", clientId, (int)response.StatusCode);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} is not a JSON object", clientId);
                    return null;
                }

                if (!root.TryGetProperty("client_id", out var idElement) || idElement.GetString() != clientId)
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} has client_id {DocumentClientId}", clientId, root.TryGetProperty("client_id", out var shown) ? shown.ToString() : "(missing)");
                    return null;
                }

                if (!SupportsPublicClient(root))
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} does not support token_endpoint_auth_method none", clientId);
                    return null;
                }

                if (!root.TryGetProperty("redirect_uris", out var urisElement) || urisElement.ValueKind != JsonValueKind.Array)
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} has no redirect_uris array", clientId);
                    return null;
                }

                var redirectUris = urisElement.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!)
                    .Where(u => u.Length > 0 && u.Length <= 2000)
                    .Take(20)
                    .ToList();

                if (redirectUris.Count == 0)
                {
                    logger.LogWarning("OAuth client metadata document {ClientId} lists no usable redirect URIs", clientId);
                    return null;
                }

                var name = root.TryGetProperty("client_name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                    ? nameElement.GetString()!
                    : new Uri(clientId).Host;

                return new StoredOAuthClient()
                {
                    ClientID = clientId,
                    ClientName = name.Length > 200 ? name[..200] : name,
                    RedirectUris = redirectUris,
                    CreatedOnUTC = DateTime.UtcNow,
                };
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not fetch OAuth client metadata document {ClientId}", clientId);
                return null;
            }
        }
    }
}
