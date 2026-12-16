using pb = global::Google.Protobuf;

namespace IT.WebServices.Fragments.Authentication.Discord
{
    public sealed partial class DiscordBulkActionProgress : pb::IMessage<DiscordBulkActionProgress>
    {
        public bool IsCanceled => CanceledOnUTC != null;
        public bool IsCompleted => CompletedOnUTC != null;

        public bool IsCompletedOrCanceled => IsCompleted || IsCanceled;
    }
}