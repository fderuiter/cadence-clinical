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

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        CancellationToken cancellationToken) =>
        CheckAsync(studyCode, siteCode, subjectCode, enrollmentId, requireStudyExists: true, cancellationToken);

    public Task<bool> IsWritableOrUnregisteredAsync(
        string studyCode,
        CancellationToken cancellationToken) =>
        CheckAsync(studyCode, siteCode: null, subjectCode: null, enrollmentId: null, requireStudyExists: false, cancellationToken);

    private async Task<bool> CheckAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        bool requireStudyExists,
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
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            LockStatus? status = await response.Content.ReadFromJsonAsync<LockStatus>(WireJson, cancellationToken).ConfigureAwait(false);
            return status is { Locked: false } && (!requireStudyExists || status.StudyExists is true);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private sealed record LockStatus(bool? StudyExists, bool? Locked);
}
