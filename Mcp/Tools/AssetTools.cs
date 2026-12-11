using Google.Protobuf;
using IT.WebServices.Authentication;
using IT.WebServices.Fragments.Content;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace IT.WebServices.Mcp.Tools
{
    public class AssetTools
    {
        private const int DefaultMaxImageBytes = 5 * 1024 * 1024;

        private static readonly HttpClient Http = CreateHttpClient();

        private readonly ONUserHelper _userHelper;
        private readonly AssetInterface.AssetInterfaceClient _assets;
        private readonly McpSettings _settings;

        public AssetTools(ONUserHelper userHelper, AssetInterface.AssetInterfaceClient assets, McpSettings settings)
        {
            _userHelper = userHelper;
            _assets = assets;
            _settings = settings;
        }

        [Authorize(Roles = RoleAbilities.ROLE_CAN_CREATE_CONTENT_OR_SERVICE)]
        [McpServerTool(Name = "CreateImageAsset")]
        [Description("Creates a new image asset and returns its record, including the AssetID to use as a featured image or in picture content. Provide the image either as base64 data (for example an image you generated) or as a public http(s) URL for the server to download. Provide exactly one of base64Data and sourceUrl.")]
        public Task<string> CreateImageAssetAsync(
            [Description("The image title.")]
            string title,
            [Description("The image file bytes, base64 encoded. JPEG, PNG, GIF or WebP.")]
            string? base64Data = null,
            [Description("A public http or https URL of a JPEG, PNG, GIF or WebP image to download.")]
            string? sourceUrl = null,
            [Description("The image caption.")]
            string caption = "",
            [Description("The image width in pixels, if known.")]
            int width = 0,
            [Description("The image height in pixels, if known.")]
            int height = 0,
            CancellationToken cancellationToken = default)
        {
            return McpTool.RunAsync(async () =>
            {
                await _settings.RequireWriteAsync(McpSection.Cms);

                var hasData = !string.IsNullOrWhiteSpace(base64Data);
                var hasUrl = !string.IsNullOrWhiteSpace(sourceUrl);
                if (hasData == hasUrl)
                    throw new McpToolError("invalid_request", "Provide exactly one of base64Data and sourceUrl.").ToException();

                var limit = (await _settings.GetAsync()).Limits?.MaxBodyBytes ?? 0;
                var max = limit > 0 ? (long)limit : DefaultMaxImageBytes;

                var bytes = hasData ? DecodeBase64(base64Data!, max) : await DownloadAsync(sourceUrl!, max, cancellationToken);

                var mimeType = Sniff(bytes)
                    ?? throw new McpToolError("invalid_request", "The data is not a JPEG, PNG, GIF or WebP image.").ToException();

                var res = await _assets.CreateAssetAsync(new CreateAssetRequest
                {
                    Image = new ImageAssetData
                    {
                        Public = new ImageAssetPublicData
                        {
                            Title = title ?? string.Empty,
                            Caption = caption ?? string.Empty,
                            MimeType = mimeType,
                            Width = (uint)Math.Max(0, width),
                            Height = (uint)Math.Max(0, height),
                            Data = ByteString.CopyFrom(bytes)
                        },
                        Private = new ImageAssetPrivateData()
                    }
                }, _userHelper.GetGrpcCallOptions(cancellationToken));

                res.Error.ThrowIfError();

                var record = res.Record?.Image.OrNotFound("Asset");
                record!.Public.Data.Data = ByteString.Empty;

                return record.ToJson();
            });
        }

        private static byte[] DecodeBase64(string data, long max)
        {
            if (data.Length / 4 * 3L > max + 3)
                throw TooLarge(max);

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(data);
            }
            catch (FormatException)
            {
                throw new McpToolError("invalid_request", "base64Data is not valid base64.").ToException();
            }

            if (bytes.Length > max)
                throw TooLarge(max);

            return bytes;
        }

        private static async Task<byte[]> DownloadAsync(string url, long max, CancellationToken ct)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new McpToolError("invalid_request", "sourceUrl must be an absolute http or https URL.").ToException();

            try
            {
                using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);

                if (!response.IsSuccessStatusCode)
                    throw new McpToolError("invalid_request", $"The image URL returned {(int)response.StatusCode}. Redirects are not followed.").ToException();

                if (response.Content.Headers.ContentLength > max)
                    throw TooLarge(max);

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk, ct)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > max)
                        throw TooLarge(max);
                }

                return buffer.ToArray();
            }
            catch (HttpRequestException ex)
            {
                throw new McpToolError("invalid_request", $"The image could not be downloaded: {ex.Message}").ToException();
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new McpToolError("unavailable", "The image download timed out.", Retryable: true).ToException();
            }
        }

        private static Exception TooLarge(long max) =>
            new McpToolError("invalid_request", $"The image is larger than the limit of {max} bytes.").ToException();

        private static string? Sniff(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return "image/jpeg";
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
                return "image/png";
            if (b.Length > 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'8')
                return "image/gif";
            if (b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
                && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P')
                return "image/webp";
            return null;
        }

        private static HttpClient CreateHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(10),
                ConnectCallback = async (context, ct) =>
                {
                    var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct)).Where(IsPublic).ToArray();
                    if (addresses.Length == 0)
                        throw new HttpRequestException("That address is not allowed.");

                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }
            };

            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        }

        private static bool IsPublic(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (IPAddress.IsLoopback(ip))
                return false;

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var v6 = ip.GetAddressBytes();
                return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (v6[0] & 0xFE) == 0xFC || ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Any));
            }

            var b = ip.GetAddressBytes();
            return !(b[0] == 0
                || b[0] == 10
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || b[0] >= 224);
        }
    }
}
