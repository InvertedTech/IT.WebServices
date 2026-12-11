using Google.Protobuf;
using System.Collections.Generic;
using System.Linq;

namespace IT.WebServices.Mcp
{
    public static class McpJson
    {
        public static string ToJson(this IMessage message) => JsonFormatter.Default.Format(message);

        public static string ToJsonArray<T>(this IEnumerable<T>? messages) where T : IMessage =>
            "[" + string.Join(",", (messages ?? Enumerable.Empty<T>()).Select(m => m.ToJson())) + "]";
    }
}
