using System;
using System.Collections.Generic;
using System.Threading;

namespace IT.WebServices.Mcp
{
    public record McpRateLimitHit(string Kind, string Window, uint Limit, TimeSpan RetryAfter);

    // Site-wide limits on MCP tool calls, from McpPrivateRecord.Limits. A limit of 0 means no limit.
    // Counts are kept in memory by this process: they start again when the service restarts,
    // and each instance counts on its own if more than one is running.
    public class McpRateLimiter
    {
        private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan Day = TimeSpan.FromDays(1);

        private readonly TimeProvider _time;
        private readonly object _lock = new();
        private readonly Queue<DateTimeOffset> _readsLastMinute = new();
        private readonly Queue<DateTimeOffset> _writesLastMinute = new();
        private readonly Queue<DateTimeOffset> _writesLastDay = new();

        public McpRateLimiter(TimeProvider time)
        {
            _time = time;
        }

        // Returns null and counts the call when it is allowed, or the limit it ran into.
        public McpRateLimitHit? TryAcquireRead(uint perMinute)
        {
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                Prune(_readsLastMinute, now - Minute);

                var hit = Check(_readsLastMinute, perMinute, Minute, now, "read", "minute");
                if (hit != null)
                    return hit;

                _readsLastMinute.Enqueue(now);
                return null;
            }
        }

        public McpRateLimitHit? TryAcquireWrite(uint perMinute, uint perDay)
        {
            lock (_lock)
            {
                var now = _time.GetUtcNow();
                Prune(_writesLastMinute, now - Minute);
                Prune(_writesLastDay, now - Day);

                var dayHit = Check(_writesLastDay, perDay, Day, now, "write", "day");
                if (dayHit != null)
                    return dayHit;

                var minuteHit = Check(_writesLastMinute, perMinute, Minute, now, "write", "minute");
                if (minuteHit != null)
                    return minuteHit;

                _writesLastMinute.Enqueue(now);
                _writesLastDay.Enqueue(now);
                return null;
            }
        }

        private static McpRateLimitHit? Check(Queue<DateTimeOffset> calls, uint limit, TimeSpan window, DateTimeOffset now, string kind, string windowName)
        {
            if (limit == 0 || calls.Count < limit)
                return null;

            var retryAfter = calls.Peek() + window - now;
            return new McpRateLimitHit(kind, windowName, limit, retryAfter < TimeSpan.Zero ? TimeSpan.Zero : retryAfter);
        }

        private static void Prune(Queue<DateTimeOffset> calls, DateTimeOffset cutoff)
        {
            while (calls.Count > 0 && calls.Peek() <= cutoff)
                calls.Dequeue();
        }
    }

    // One per tool call (set by McpTool.RunAsync), so a call that passes several permission
    // checks, such as UpdateContent on a published item, is counted once.
    internal sealed class McpCallContext
    {
        private static readonly AsyncLocal<McpCallContext?> CurrentValue = new();

        public static McpCallContext? Current => CurrentValue.Value;

        public bool ReadCounted { get; set; }
        public bool WriteCounted { get; set; }

        public static void Begin() => CurrentValue.Value = new McpCallContext();
    }
}
