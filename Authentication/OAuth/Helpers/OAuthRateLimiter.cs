using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace IT.WebServices.Authentication.OAuth.Helpers
{
    public class OAuthRateLimiter
    {
        private readonly ConcurrentDictionary<string, Queue<DateTime>> calls = new();

        public bool TryAcquire(string key, int max, TimeSpan window)
        {
            var now = DateTime.UtcNow;
            var queue = calls.GetOrAdd(key, _ => new Queue<DateTime>());

            lock (queue)
            {
                while (queue.Count > 0 && queue.Peek() <= now - window)
                    queue.Dequeue();

                if (queue.Count >= max)
                    return false;

                queue.Enqueue(now);
                return true;
            }
        }
    }
}
