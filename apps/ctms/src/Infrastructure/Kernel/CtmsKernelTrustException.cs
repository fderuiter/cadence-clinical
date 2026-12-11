using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Apps.Ctms.Infrastructure.Kernel;

/// <summary>
/// Structured HTTP error returned by the Kernel trust API (<c>/api/v1/kernel/*</c>) so Atlas DoA workflows
/// translate upstream <c>400</c>/<c>403</c>/<c>409</c> failures into RFC 9457 ProblemDetails instead of unhandled <c>500</c>s.
/// </summary>
public sealed class CtmsKernelTrustException : Exception
{
    public CtmsKernelTrustException(
        HttpStatusCode statusCode,
        string title,
        string detail,
        string? errorCode = null,
        Exception? innerException = null)
        : base(detail, innerException)
    {
        StatusCode = statusCode;
        Title = title;
        Detail = detail;
        ErrorCode = errorCode;
    }

    public HttpStatusCode StatusCode { get; }

    public string Title { get; }

    public string Detail { get; }

    public string? ErrorCode { get; }

    internal static async Task<CtmsKernelTrustException> FromResponseAsync(
        HttpResponseMessage response,
        string fallbackTitle,
        string fallbackDetail,
        CancellationToken ct)
    {
        string title = fallbackTitle;
        string detail = fallbackDetail;
        string? errorCode = null;

        try
        {
            string raw = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("title", out var titleProp)
                        && titleProp.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(titleProp.GetString()))
                    {
                        title = titleProp.GetString()!;
                    }

                    if (doc.RootElement.TryGetProperty("detail", out var detailProp)
                        && detailProp.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(detailProp.GetString()))
                    {
                        detail = detailProp.GetString()!;
                    }

                    if (doc.RootElement.TryGetProperty("code", out var codeProp)
                        && codeProp.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(codeProp.GetString()))
                    {
                        errorCode = codeProp.GetString();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON upstream error body; preserve structured fallback title/detail without leaking raw body.
        }

        return new CtmsKernelTrustException(response.StatusCode, title, detail, errorCode);
    }
}
