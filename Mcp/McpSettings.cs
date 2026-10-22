using IT.WebServices.Fragments.Settings;
using IT.WebServices.Settings;
using ModelContextProtocol;
using System.Threading.Tasks;

namespace IT.WebServices.Mcp
{
    public class McpSettings
    {
        private readonly ISettingsService settingsService;

        public McpSettings(ISettingsService settingsService)
        {
            this.settingsService = settingsService;
        }

        public async Task<McpPrivateRecord> GetAsync()
        {
            var data = await settingsService.GetAdminDataInternal();
            return data?.Private?.MCP ?? new McpPrivateRecord();
        }

        public async Task<bool> IsEnabledAsync() => (await GetAsync()).Enabled;

        public async Task<bool> CanReadAsync(McpSection section)
        {
            var s = await GetAsync();
            return s.Enabled && IsSectionOn(s, section) && IsReadOn(s, section);
        }

        public async Task<bool> CanWriteAsync(McpSection section)
        {
            var s = await GetAsync();
            return s.Enabled && !s.ReadOnly && IsSectionOn(s, section);
        }

        public async Task RequireReadAsync(McpSection section)
        {
            var s = await GetAsync();

            if (!s.Enabled)
                throw Disabled("MCP is turned off.");
            if (!IsSectionOn(s, section))
                throw Disabled($"{section} tools are turned off in the MCP settings.");
            if (!IsReadOn(s, section))
                throw Disabled($"Reading {section} is turned off in the MCP settings.");
        }

        public async Task RequireWriteAsync(McpSection section)
        {
            var s = await GetAsync();

            if (!s.Enabled)
                throw Disabled("MCP is turned off.");
            if (!IsSectionOn(s, section))
                throw Disabled($"{section} tools are turned off in the MCP settings.");
            if (s.ReadOnly)
                throw Disabled("MCP is in read-only mode.");
            if (!IsEditDraftsOn(s, section))
                throw Disabled($"Editing {section} drafts is turned off in the MCP settings.");
        }

        private static bool IsEditDraftsOn(McpPrivateRecord s, McpSection section) => section switch
        {
            McpSection.Cms => s.Cms?.EditDrafts == true,
            McpSection.Pages => s.Pages?.EditDrafts == true,
            _ => false
        };

        public async Task RequirePublishAsync()
        {
            await RequireWriteAsync(McpSection.Cms);

            var s = await GetAsync();
            if (s.Cms?.Publish != true)
                throw Disabled("Publishing is turned off in the MCP settings.");

            var owner = await GetOwnerAsync();
            if (!owner.AllowAgentPublish)
                throw Disabled("The owner has not allowed agents to publish.");
        }

        public async Task RequireDeleteAsync()
        {
            await RequireWriteAsync(McpSection.Cms);

            var s = await GetAsync();
            if (s.Cms?.Delete != true)
                throw Disabled("Deleting is turned off in the MCP settings.");

            var owner = await GetOwnerAsync();
            if (!owner.AllowAgentDelete)
                throw Disabled("The owner has not allowed agents to delete.");
        }

        public async Task RequireModerateAsync()
        {
            var s = await GetAsync();

            if (!s.Enabled)
                throw Disabled("MCP is turned off.");
            if (!s.CommentsEnabled)
                throw Disabled("Comments tools are turned off in the MCP settings.");
            if (s.ReadOnly)
                throw Disabled("MCP is in read-only mode.");
            if (s.Comments?.Moderate != true)
                throw Disabled("Comment moderation is turned off in the MCP settings.");
        }

        private async Task<McpOwnerRecord> GetOwnerAsync()
        {
            var data = await settingsService.GetOwnerDataInternal();
            return data?.Owner?.MCP ?? new McpOwnerRecord();
        }

        private static McpException Disabled(string message) => new McpToolError("disabled", message).ToException();

        private static bool IsSectionOn(McpPrivateRecord s, McpSection section) => section switch
        {
            McpSection.Cms => s.CmsEnabled,
            McpSection.Comments => s.CommentsEnabled,
            McpSection.Pages => s.PagesEnabled,
            _ => false
        };

        private static bool IsReadOn(McpPrivateRecord s, McpSection section) => section switch
        {
            McpSection.Cms => s.Cms?.Read == true,
            McpSection.Comments => s.Comments?.Read == true,
            McpSection.Pages => s.Pages?.Read == true,
            _ => false
        };
    }

    public enum McpSection { Cms, Comments, Pages }
}
