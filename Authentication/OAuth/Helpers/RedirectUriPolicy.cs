using IT.WebServices.Settings;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class RedirectUriPolicy
    {
        private readonly ISettingsService settingsService;

        public RedirectUriPolicy(ISettingsService settingsService)
        {
            this.settingsService = settingsService;
        }

        public async Task<bool> IsMcpEnabled()
        {
            var data = await settingsService.GetAdminDataInternal();
            return data?.Private?.MCP?.Enabled == true;
        }

        public async Task<bool> IsAllowed(string redirectUri)
        {
            if (!TryParse(redirectUri, out var uri))
                return false;

            if (IsLoopback(uri))
                return true;

            if (uri.Scheme != Uri.UriSchemeHttps)
                return false;

            var data = await settingsService.GetAdminDataInternal();
            var allowList = data?.Private?.MCP?.RedirectUriAllowList;
            if (allowList == null)
                return false;

            return allowList.Any(a => IsAllowListMatch(a.Trim(), redirectUri));
        }

        public static bool IsValidAllowListEntry(string entry)
        {
            var value = entry.EndsWith('*') ? entry[..^1] : entry;

            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
                return false;

            return !entry.EndsWith('*') || (value.EndsWith('/') && string.IsNullOrEmpty(uri.Query));
        }

        private static bool IsAllowListMatch(string entry, string redirectUri)
        {
            if (!IsValidAllowListEntry(entry))
                return false;

            if (!entry.EndsWith('*'))
                return string.Equals(entry, redirectUri, StringComparison.Ordinal);

            return redirectUri.StartsWith(entry[..^1], StringComparison.Ordinal);
        }

        public static bool Matches(string registered, string requested)
        {
            if (string.Equals(registered, requested, StringComparison.Ordinal))
                return true;

            if (!TryParse(registered, out var a) || !TryParse(requested, out var b))
                return false;

            return IsLoopback(a)
                && IsLoopback(b)
                && a.Scheme == b.Scheme
                && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
                && a.AbsolutePath == b.AbsolutePath
                && a.Query == b.Query;
        }

        private static bool TryParse(string value, out Uri uri)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri!))
                return false;

            return string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo);
        }

        private static bool IsLoopback(Uri uri)
        {
            return uri.Scheme == Uri.UriSchemeHttp
                && (uri.Host == "localhost" || uri.Host == "127.0.0.1" || uri.Host == "[::1]");
        }
    }
}
