using IT.WebServices.Authentication.OAuth.Data;
using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class AgentConnectionValidator : IAgentConnectionValidator
    {
        private static readonly TimeSpan ActiveCacheTime = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan InactiveCacheTime = TimeSpan.FromSeconds(5);

        private readonly IOAuthRefreshTokenDataProvider refreshTokenProvider;
        private readonly ConcurrentDictionary<Guid, (bool Active, DateTime CheckedOnUTC)> cache = new();

        public AgentConnectionValidator(IOAuthRefreshTokenDataProvider refreshTokenProvider)
        {
            this.refreshTokenProvider = refreshTokenProvider;
        }

        public async Task<bool> IsActive(Guid connectionId)
        {
            var now = DateTime.UtcNow;

            if (cache.TryGetValue(connectionId, out var entry)
                && now - entry.CheckedOnUTC < (entry.Active ? ActiveCacheTime : InactiveCacheTime))
                return entry.Active;

            var active = await refreshTokenProvider.IsConnectionActive(connectionId);
            if (active == null)
                return false;

            cache[connectionId] = (active.Value, now);

            return active.Value;
        }

        public void Forget()
        {
            cache.Clear();
        }
    }
}
