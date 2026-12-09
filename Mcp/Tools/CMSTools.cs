using IT.WebServices.Authentication;
using IT.WebServices.Fragments.Content;
using IT.WebServices.Settings;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace IT.WebServices.Mcp.Tools
{
    public class CMSTools
    {
        private readonly ONUserHelper _userHelper;
        private readonly ContentInterface.ContentInterfaceClient _content;
        private readonly McpSettings _settings;
        private readonly ISettingsService _siteSettings;

        public CMSTools(ONUserHelper userHelper, ContentInterface.ContentInterfaceClient content, McpSettings settings, ISettingsService siteSettings)
        {
            _userHelper = userHelper;
            _content = content;
            _settings = settings;
            _siteSettings = siteSettings;
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "ListCategories")]
        [Description("Lists the site's content categories. Put CategoryId values in CategoryIds when drafting or updating content. A category with a ParentCategoryId is a subcategory of that category.")]
        public Task<string> ListCategoriesAsync()
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var data = await _siteSettings.GetPublicDataInternal();

                return data?.Public?.CMS?.Categories.ToJsonArray() ?? "[]";
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "ListChannels")]
        [Description("Lists the site's channels. Put ChannelId values in ChannelIds when drafting or updating content. A channel with a ParentChannelId is a sub-channel of that channel.")]
        public Task<string> ListChannelsAsync()
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var data = await _siteSettings.GetPublicDataInternal();

                return data?.Public?.CMS?.Channels.ToJsonArray() ?? "[]";
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "ListContent")]
        [Description("Lists the content available in the CMS, newest first, including unpublished drafts. Returns one page of records with paging totals.")]
        public Task<string> ListContentAsync(
            [Description("The number of content items to retrieve per page (1 to 100).")]
            int pageSize = 25,
            [Description("The starting offset for pagination.")]
            int pageOffsetStart = 0,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var res = await _content.GetAllContentAdminAsync(new GetAllContentAdminRequest
                {
                    PageSize = McpTool.PageSize(pageSize),
                    PageOffset = McpTool.PageOffset(pageOffsetStart)
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                return res.ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "SearchContent")]
        [Description("Searches content items by a text query. Returns one page of matching records with paging totals.")]
        public Task<string> SearchContent(
            [Description("The text to search for.")]
            string query,
            [Description("The number of content items to retrieve per page (1 to 100).")]
            int pageSize = 25,
            [Description("The starting offset for pagination.")]
            int pageOffsetStart = 0,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var res = await _content.SearchContentAsync(new SearchContentRequest
                {
                    PageSize = McpTool.PageSize(pageSize),
                    PageOffset = McpTool.PageOffset(pageOffsetStart),
                    Query = query ?? string.Empty
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                return res.ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "GetContent")]
        [Description("Gets the full record of one content item by its ID, including unpublished drafts.")]
        public Task<string> GetContentAsync(
            [Description("The ID (a GUID) of the content item to retrieve.")]
            string id,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var res = await _content.GetContentAdminAsync(new GetContentAdminRequest
                {
                    ContentID = id
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "GetContentByUrl")]
        [Description("Gets a content item by its public URL slug, as a visitor would see it.")]
        public Task<string> GetContentByUrlAsync(
            [Description("The content URL slug, for example the last part of an article address.")]
            string url,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireReadAsync(McpSection.Cms);

                var res = await _content.GetContentByUrlAsync(new GetContentByUrlRequest
                {
                    ContentUrl = url
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "DraftContent")]
        [Description("Creates a new unpublished draft content item. Creating a draft never publishes it: publish it afterwards with PublishContent if publishing is allowed in the MCP settings, or leave it for a person to publish from the admin site. Get the IDs for CategoryIds and ChannelIds from ListCategories and ListChannels.")]
        public Task<string> DraftContentAsync(
            [Description("The body of the content request")] CreateContentRequest req,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireWriteAsync(McpSection.Cms);

                req.Private ??= new ContentPrivateData();

                var res = await _content.CreateContentAsync(req, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT)]
        [McpServerTool(Name = "UpdateContent")]
        [Description("Replaces the public and private data of an existing content item. Send the full record as returned by GetContent, with your changes applied. Fails with a conflict if the item changed since you read it.")]
        public Task<string> UpdateContentAsync(
            [Description("The full modify request: ContentID, Public and Private.")] ModifyContentRequest req,
            [Description("The record's modifiedOnUTC value as you last read it from GetContent, as an ISO 8601 timestamp. If the record has no modifiedOnUTC because it was never edited, send its createdOnUTC instead. Used to detect changes made by someone else.")]
            string expectedModifiedOnUtc,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireWriteAsync(McpSection.Cms);

                var options = _userHelper.GetGrpcCallOptions(cancellationToken);

                var current = await _content.GetContentAdminAsync(new GetContentAdminRequest
                {
                    ContentID = req.ContentID
                }, options);

                var record = current.Record.OrNotFound("Content");

                var lastChanged = record.Public.ModifiedOnUTC ?? record.Public.CreatedOnUTC;

                if (!System.DateTimeOffset.TryParse(expectedModifiedOnUtc, out var expected)
                    || lastChanged?.ToDateTimeOffset() != expected.ToUniversalTime())
                    throw new McpToolError("conflict", "The content changed since you read it. Read it again and retry.", Retryable: true).ToException();

                if (record.Public.PublishOnUTC != null)
                    await _settings.RequirePublishAsync();

                var res = await _content.ModifyContentAsync(req, options);

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_PUBLISH)]
        [McpServerTool(Name = "PublishContent")]
        [Description("Publishes a content item, now or at a future time. Requires publishing to be allowed in the MCP settings.")]
        public Task<string> PublishContentAsync(
            [Description("The ID (a GUID) of the content item.")]
            string id,
            [Description("When to publish, as an ISO 8601 timestamp. Leave empty to publish now.")]
            string? publishOnUtc = null,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequirePublishAsync();

                var req = new PublishContentRequest { ContentID = id };

                if (!string.IsNullOrWhiteSpace(publishOnUtc))
                {
                    if (!System.DateTimeOffset.TryParse(publishOnUtc, out var when))
                        throw new McpToolError("invalid_request", "publishOnUtc is not a valid timestamp.").ToException();

                    req.PublishOnUTC = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(when);
                }

                var res = await _content.PublishContentAsync(req, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_PUBLISH)]
        [McpServerTool(Name = "UnpublishContent")]
        [Description("Takes a content item back to an unpublished draft. Requires publishing to be allowed in the MCP settings.")]
        public Task<string> UnpublishContentAsync(
            [Description("The ID (a GUID) of the content item.")]
            string id,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequirePublishAsync();

                var res = await _content.UnpublishContentAsync(new UnpublishContentRequest
                {
                    ContentID = id
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_PUBLISH)]
        [McpServerTool(Name = "DeleteContent")]
        [Description("Deletes a content item. Requires deleting to be allowed in the MCP settings.")]
        public Task<string> DeleteContentAsync(
            [Description("The ID (a GUID) of the content item.")]
            string id,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireDeleteAsync();

                var res = await _content.DeleteContentAsync(new DeleteContentRequest
                {
                    ContentID = id
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_PUBLISH)]
        [McpServerTool(Name = "UndeleteContent")]
        [Description("Restores a deleted content item. Requires deleting to be allowed in the MCP settings.")]
        public Task<string> UndeleteContentAsync(
            [Description("The ID (a GUID) of the content item.")]
            string id,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireDeleteAsync();

                var res = await _content.UndeleteContentAsync(new UndeleteContentRequest
                {
                    ContentID = id
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                return res.Record.OrNotFound("Content").ToJson();
            });
        }
    }
}
