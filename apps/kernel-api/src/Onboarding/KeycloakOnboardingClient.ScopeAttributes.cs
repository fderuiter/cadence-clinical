using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Kernel.Host.Onboarding;

internal sealed partial class HttpKeycloakOnboardingClient
{
    private async Task AppendUserStudyScopeAsync(
        string baseUrl,
        string realm,
        string accessToken,
        string subjectId,
        string? tenantCode,
        string studyCode,
        CancellationToken cancellationToken)
    {
        string userUrl = $"{baseUrl}/admin/realms/{Uri.EscapeDataString(realm)}/users/{Uri.EscapeDataString(subjectId)}";
        using var getRequest = Authorized(HttpMethod.Get, userUrl, accessToken);
        using var getResponse = await httpClient.SendAsync(getRequest, cancellationToken).ConfigureAwait(false);
        if (!getResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak user lookup returned HTTP {(int)getResponse.StatusCode}.");
        }

        if (JsonNode.Parse(await getResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) is not JsonObject user)
        {
            throw new KeycloakOnboardingException("Keycloak user representation was invalid JSON.");
        }

        if (user["attributes"] is not JsonObject attributes)
        {
            attributes = new JsonObject();
            user["attributes"] = attributes;
        }

        var existingTenants = ReadAttributeStrings(attributes, "tenant_id");
        if (existingTenants.Count > 0 && !string.IsNullOrWhiteSpace(tenantCode)
            && !existingTenants.Any(t => string.Equals(t, tenantCode.Trim(), StringComparison.Ordinal)))
        {
            return;
        }

        if (existingTenants.Count == 0 && !string.IsNullOrWhiteSpace(tenantCode))
        {
            attributes["tenant_id"] = new JsonArray(tenantCode.Trim());
        }

        var mergedStudies = MergeExplicitScopeValues(ReadAttributeStrings(attributes, "study_ids"), [studyCode]);
        WriteOrRemoveScopeAttribute(attributes, "study_ids", mergedStudies);

        using var putRequest = AuthorizedJson(HttpMethod.Put, userUrl, accessToken, user);
        using var putResponse = await httpClient.SendAsync(putRequest, cancellationToken).ConfigureAwait(false);
        if (!putResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak user attribute update returned HTTP {(int)putResponse.StatusCode}.");
        }
    }

    private async Task AppendUserSiteScopeAsync(
        string baseUrl,
        string realm,
        string accessToken,
        string subjectId,
        string? tenantCode,
        string siteCode,
        CancellationToken cancellationToken)
    {
        string userUrl = $"{baseUrl}/admin/realms/{Uri.EscapeDataString(realm)}/users/{Uri.EscapeDataString(subjectId)}";
        using var getRequest = Authorized(HttpMethod.Get, userUrl, accessToken);
        using var getResponse = await httpClient.SendAsync(getRequest, cancellationToken).ConfigureAwait(false);
        if (!getResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak user lookup returned HTTP {(int)getResponse.StatusCode}.");
        }

        if (JsonNode.Parse(await getResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) is not JsonObject user)
        {
            throw new KeycloakOnboardingException("Keycloak user representation was invalid JSON.");
        }

        if (user["attributes"] is not JsonObject attributes)
        {
            attributes = new JsonObject();
            user["attributes"] = attributes;
        }

        var existingTenants = ReadAttributeStrings(attributes, "tenant_id");
        if (existingTenants.Count > 0 && !string.IsNullOrWhiteSpace(tenantCode)
            && !existingTenants.Any(t => string.Equals(t, tenantCode.Trim(), StringComparison.Ordinal)))
        {
            return;
        }

        if (existingTenants.Count == 0 && !string.IsNullOrWhiteSpace(tenantCode))
        {
            attributes["tenant_id"] = new JsonArray(tenantCode.Trim());
        }

        var mergedSites = MergeExplicitScopeValues(ReadAttributeStrings(attributes, "site_id"), [siteCode]);
        WriteOrRemoveScopeAttribute(attributes, "site_id", mergedSites);

        using var putRequest = AuthorizedJson(HttpMethod.Put, userUrl, accessToken, user);
        using var putResponse = await httpClient.SendAsync(putRequest, cancellationToken).ConfigureAwait(false);
        if (!putResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak user attribute update returned HTTP {(int)putResponse.StatusCode}.");
        }
    }

    private static List<string> ReadAttributeStrings(JsonObject attributes, string key)
    {
        var results = new List<string>();
        if (attributes[key] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node?.GetValue<string>() is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value))
                {
                    results.Add(value.Trim());
                }
            }
        }
        else if (attributes[key] is JsonValue scalar
            && scalar.TryGetValue<string>(out var single)
            && !string.IsNullOrWhiteSpace(single))
        {
            results.Add(single.Trim());
        }

        return results;
    }

    private static List<string> MergeExplicitScopeValues(IEnumerable<string> existing, IEnumerable<string> incoming)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        foreach (string candidate in existing.Concat(incoming))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            string trimmed = candidate.Trim();
            if (string.Equals(trimmed, "*", StringComparison.Ordinal))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                ordered.Add(trimmed);
            }
        }

        return ordered;
    }

    private static void WriteOrRemoveScopeAttribute(JsonObject attributes, string key, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            attributes.Remove(key);
            return;
        }

        var array = new JsonArray();
        foreach (string value in values)
        {
            array.Add(value);
        }

        attributes[key] = array;
    }

    private async Task AssignRealmRolesAsync(
        string baseUrl,
        string realm,
        string accessToken,
        string subjectId,
        IReadOnlyList<string> realmRoles,
        CancellationToken cancellationToken)
    {
        if (realmRoles.Count == 0)
        {
            return;
        }

        var representations = new JsonArray();
        foreach (string roleName in realmRoles)
        {
            string roleUrl = $"{baseUrl}/admin/realms/{Uri.EscapeDataString(realm)}/roles/{Uri.EscapeDataString(roleName)}";
            using var roleRequest = Authorized(HttpMethod.Get, roleUrl, accessToken);
            using var roleResponse = await httpClient.SendAsync(roleRequest, cancellationToken).ConfigureAwait(false);
            if (!roleResponse.IsSuccessStatusCode)
            {
                throw new KeycloakOnboardingException($"Keycloak role lookup for '{roleName}' returned HTTP {(int)roleResponse.StatusCode}.");
            }

            if (JsonNode.Parse(await roleResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) is JsonObject roleObj
                && roleObj["id"]?.GetValue<string>() is { Length: > 0 } id
                && roleObj["name"]?.GetValue<string>() is { Length: > 0 } name)
            {
                representations.Add(new JsonObject
                {
                    ["id"] = id,
                    ["name"] = name,
                });
            }
        }

        if (representations.Count == 0)
        {
            return;
        }

        string mappingUrl = $"{baseUrl}/admin/realms/{Uri.EscapeDataString(realm)}/users/{Uri.EscapeDataString(subjectId)}/role-mappings/realm";
        using var postRequest = AuthorizedJson(HttpMethod.Post, mappingUrl, accessToken, representations);
        using var postResponse = await httpClient.SendAsync(postRequest, cancellationToken).ConfigureAwait(false);
        if (!postResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak realm role assignment returned HTTP {(int)postResponse.StatusCode}.");
        }
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string accessToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static HttpRequestMessage AuthorizedJson(HttpMethod method, string url, string accessToken, JsonNode payload)
    {
        var request = Authorized(method, url, accessToken);
        request.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    [LoggerMessage(EventId = 2590, Level = LogLevel.Warning, Message = "KeycloakAdmin configuration is incomplete; refusing claim writeback for subject {SubjectId} -> {TenantCode}")]
    private static partial void LogWritebackMisconfigured(ILogger logger, string subjectId, string tenantCode);

    [LoggerMessage(EventId = 2591, Level = LogLevel.Information, Message = "Assigned trial tenant {TenantCode}, sandbox site scope, and initial roles in Keycloak for subject {SubjectId}")]
    private static partial void LogWritebackCompleted(ILogger logger, string subjectId, string tenantCode);

    [LoggerMessage(EventId = 2592, Level = LogLevel.Warning, Message = "Keycloak writeback failed for subject {SubjectId} -> {TenantCode}")]
    private static partial void LogWritebackFailed(ILogger logger, Exception exception, string subjectId, string tenantCode);

    [LoggerMessage(EventId = 2593, Level = LogLevel.Debug, Message = "KeycloakAdmin:BaseUrl is unset; skipped explicit study_ids sync for subject {SubjectId} -> {StudyCode}")]
    private static partial void LogStudyScopeSkipped(ILogger logger, string subjectId, string studyCode);

    [LoggerMessage(EventId = 2594, Level = LogLevel.Information, Message = "Appended explicit study scope {StudyCode} in Keycloak for subject {SubjectId}")]
    private static partial void LogStudyScopeSynced(ILogger logger, string subjectId, string studyCode);

    [LoggerMessage(EventId = 2596, Level = LogLevel.Warning, Message = "Failed to append explicit study scope {StudyCode} in Keycloak for subject {SubjectId}")]
    private static partial void LogStudyScopeSyncFailed(ILogger logger, Exception exception, string subjectId, string studyCode);

    [LoggerMessage(EventId = 2597, Level = LogLevel.Debug, Message = "KeycloakAdmin:BaseUrl is unset; skipped explicit site_id sync for subject {SubjectId} -> {SiteCode}")]
    private static partial void LogSiteScopeSkipped(ILogger logger, string subjectId, string siteCode);

    [LoggerMessage(EventId = 2598, Level = LogLevel.Information, Message = "Appended explicit site scope {SiteCode} in Keycloak for subject {SubjectId}")]
    private static partial void LogSiteScopeSynced(ILogger logger, string subjectId, string siteCode);

    [LoggerMessage(EventId = 2599, Level = LogLevel.Warning, Message = "Failed to append explicit site scope {SiteCode} in Keycloak for subject {SubjectId}")]
    private static partial void LogSiteScopeSyncFailed(ILogger logger, Exception exception, string subjectId, string siteCode);
}
