using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.WebUtilities;

namespace Cadence.Platform.Host;

internal sealed class KernelClinicalWriteLock(HttpClient client) : IGxPClinicalWriteLock
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) =>
        IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

    public async Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        CancellationToken cancellationToken)
    {
        var scope = new Dictionary<string, string?>
        {
            ["study_code"] = studyCode,
            ["site_code"] = siteCode,
            ["subject_code"] = subjectCode,
        };
        if (enrollmentId is { } eid && eid != Guid.Empty)
        {
            scope["enrollment_id"] = eid.ToString("D");
        }

        string path = QueryHelpers.AddQueryString("/api/v1/kernel/locks/in-force", scope);
        try
        {
            using HttpResponseMessage response = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                && await response.Content.ReadFromJsonAsync<LockStatus>(WireJson, cancellationToken).ConfigureAwait(false)
                    is { StudyExists: true, Locked: false };
        }
        catch (Exception error) when (error is HttpRequestException or JsonException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private sealed record LockStatus(bool? StudyExists, bool? Locked);
}
