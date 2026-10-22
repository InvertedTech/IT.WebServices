using Google.Protobuf;

namespace IT.WebServices.Mcp
{
    public static class McpJson
    {
        public static string ToJson(this IMessage message) => JsonFormatter.Default.Format(message);
    }
}
