using IT.WebServices.Models;
using Microsoft.AspNetCore.Http;

namespace IT.WebServices.Helpers
{
    public static class PublicUrl
    {
        public static string GetBaseUrl(HttpRequest request, AppSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.PublicBaseUrl))
                return settings.PublicBaseUrl.Trim().TrimEnd('/');

            return $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
        }
    }
}
