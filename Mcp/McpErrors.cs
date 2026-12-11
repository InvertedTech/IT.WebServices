using Grpc.Core;
using IT.WebServices.Fragments;
using ModelContextProtocol;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace IT.WebServices.Mcp
{
    public record McpFieldIssue(string Path, string Rule, string Message);

    public record McpToolError(
        string Code,
        string Message,
        IReadOnlyList<McpFieldIssue>? Issues = null,
        bool Retryable = false,
        int? RetryAfterSeconds = null);

    public static class McpErrors
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static McpException ToException(this McpToolError error) =>
            new(JsonSerializer.Serialize(error, Json));

        public static McpToolError ToToolError(this APIError e)
        {
            var code = MapReason(e.Reason);
            var issues = e.Validation.Count == 0
                ? null
                : e.Validation.Select(v => new McpFieldIssue(v.Field, v.Code, v.Message)).ToList();

            return new McpToolError(code, string.IsNullOrWhiteSpace(e.Message) ? code : e.Message, issues, code == "unavailable");
        }

        public static void ThrowIfError(this APIError? e)
        {
            if (e is null || e.Reason == APIErrorReason.ErrorReasonNoError)
                return;

            throw e.ToToolError().ToException();
        }

        public static McpToolError ToToolError(this RpcException ex)
        {
            var detail = ex.Status.Detail;

            return ex.StatusCode switch
            {
                StatusCode.Unauthenticated => new("unauthenticated", "The token is missing, invalid or expired."),
                StatusCode.PermissionDenied => new("unauthorized", "The account behind this token is not allowed to do that."),
                StatusCode.NotFound => new("not_found", string.IsNullOrWhiteSpace(detail) ? "Not found." : detail),
                StatusCode.InvalidArgument => new("invalid_request", string.IsNullOrWhiteSpace(detail) ? "The request was not valid." : detail),
                StatusCode.AlreadyExists => new("already_exists", string.IsNullOrWhiteSpace(detail) ? "Already exists." : detail),
                StatusCode.Aborted or StatusCode.FailedPrecondition => new("conflict", string.IsNullOrWhiteSpace(detail) ? "The record changed. Read it again and retry." : detail),
                StatusCode.Unavailable or StatusCode.DeadlineExceeded => new("unavailable", "The service is not available right now.", null, true),
                _ => new("internal", "The service returned an error.")
            };
        }

        public static T OrNotFound<T>(this T? record, string what) where T : class =>
            record ?? throw new McpToolError("not_found", $"{what} was not found.").ToException();

        private static string MapReason(APIErrorReason reason) => reason switch
        {
            APIErrorReason.ErrorReasonUnauthenticated => "unauthenticated",
            APIErrorReason.ErrorReasonUnauthorized => "unauthorized",
            APIErrorReason.ErrorReasonNotFound => "not_found",
            APIErrorReason.ErrorReasonConflict => "conflict",
            APIErrorReason.ErrorReasonAlreadyExists => "already_exists",
            APIErrorReason.ErrorReasonValidationFailed
                or APIErrorReason.ErrorReasonInvalidRequest
                or APIErrorReason.ErrorReasonInvalidQuery
                or APIErrorReason.ErrorReasonInvalidContent
                or APIErrorReason.ErrorReasonInvalidFormat
                or APIErrorReason.ErrorReasonInvalidDate
                or APIErrorReason.ErrorReasonInvalidCode => "invalid_request",
            APIErrorReason.ErrorReasonServiceUnavailable
                or APIErrorReason.ErrorReasonProviderUnavailable
                or APIErrorReason.ErrorReasonProviderError
                or APIErrorReason.ErrorReasonDeliveryFailed => "unavailable",
            _ => "internal"
        };
    }

    public static class McpTool
    {
        public static async Task<T> RunAsync<T>(Func<Task<T>> body)
        {
            McpCallContext.Begin();

            try
            {
                return await body();
            }
            catch (McpException)
            {
                throw;
            }
            catch (RpcException ex)
            {
                throw ex.ToToolError().ToException();
            }
        }

        public static uint PageSize(int requested) => (uint)Math.Clamp(requested, 1, 100);

        public static uint PageOffset(int requested) => (uint)Math.Max(0, requested);
    }
}
