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

/// <summary>
/// Writes trial workspace claims (<c>tenant_id</c>, explicit <c>site_id</c>, explicit <c>study_ids</c>) and initial
/// realm roles back to the OIDC identity provider (<c>ADMIN_EDIT</c> user-profile attributes) so a subsequent token
/// refresh resolves the caller's newly provisioned kernel tenant without granting global wildcard study access (<c>*</c>).
/// </summary>
public interface IKeycloakOnboardingClient : IKernelIdentityScopeSynchronizer
{
    /// <summary>
    /// Assigns <paramref name="tenantCode"/>, <paramref name="realmRoles"/>, explicit <paramref name="siteCodes"/>,
    /// and explicit <paramref name="studyCodes"/> to <paramref name="subjectId"/>.
    /// </summary>
    Task AssignTrialWorkspaceAsync(
        string subjectId,
        string tenantCode,
        IReadOnlyList<string> realmRoles,
        IReadOnlyList<string> siteCodes,
        IReadOnlyList<string> studyCodes,
        CancellationToken cancellationToken);
}

/// <summary>Configuration for Keycloak Admin REST writeback during trial workspace bootstrap.</summary>
public sealed class KeycloakAdminOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "KeycloakAdmin";

    /// <summary>Base URL of the Keycloak server; required for fail-closed Admin REST synchronization.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Target Cadence realm containing clinical users and realm roles.</summary>
    [Required(AllowEmptyStrings = false)]
    public string Realm { get; set; } = "cadence";

    /// <summary>Realm used to authenticate the admin operator.</summary>
    [Required(AllowEmptyStrings = false)]
    public string AdminRealm { get; set; } = "master";

    /// <summary>OIDC client used for administrative token acquisition.</summary>
    [Required(AllowEmptyStrings = false)]
    public string ClientId { get; set; } = "admin-cli";

    /// <summary>Keycloak admin username.</summary>
    [Required(AllowEmptyStrings = false)]
    public string AdminUsername { get; set; } = "admin";

    /// <summary>Keycloak admin password.</summary>
    public string? AdminPassword { get; set; }

    /// <summary>Returns <see langword="true"/> when <paramref name="baseUrl"/> is an absolute HTTP or HTTPS URI.</summary>
    public static bool IsValidBaseUrl(string? baseUrl) =>
        !string.IsNullOrWhiteSpace(baseUrl)
        && Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

/// <summary>Raised when Keycloak Admin REST synchronization fails.</summary>
public sealed class KeycloakOnboardingException : Exception
{
    public KeycloakOnboardingException()
    {
    }

    public KeycloakOnboardingException(string message)
        : base(message)
    {
    }

    public KeycloakOnboardingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>HTTP implementation of <see cref="IKeycloakOnboardingClient"/> over the Keycloak 26 Admin REST API.</summary>
internal sealed partial class HttpKeycloakOnboardingClient(
    HttpClient httpClient,
    IOptions<KeycloakAdminOptions> options,
    ILogger<HttpKeycloakOnboardingClient> logger) : IKeycloakOnboardingClient
{
    public async Task AssignTrialWorkspaceAsync(
        string subjectId,
        string tenantCode,
        IReadOnlyList<string> realmRoles,
        IReadOnlyList<string> siteCodes,
        IReadOnlyList<string> studyCodes,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantCode);
        ArgumentNullException.ThrowIfNull(realmRoles);
        ArgumentNullException.ThrowIfNull(siteCodes);
        ArgumentNullException.ThrowIfNull(studyCodes);

        var config = options.Value;
        if (!IsConfigured(config))
        {
            LogWritebackMisconfigured(logger, subjectId, tenantCode);
            throw new KeycloakOnboardingException(
                "KeycloakAdmin BaseUrl, realm, client_id, and admin credentials must be configured for trial workspace synchronization.");
        }

        string baseUrl = config.BaseUrl!.Trim().TrimEnd('/');
        try
        {
            string accessToken = await AcquireAdminTokenAsync(baseUrl, config, cancellationToken).ConfigureAwait(false);
            await UpdateUserTenantAttributesAsync(
                baseUrl,
                config.Realm,
                accessToken,
                subjectId,
                tenantCode,
                siteCodes,
                studyCodes,
                preserveExistingTenantScopes: true,
                cancellationToken).ConfigureAwait(false);
            await AssignRealmRolesAsync(baseUrl, config.Realm, accessToken, subjectId, realmRoles, cancellationToken).ConfigureAwait(false);
            LogWritebackCompleted(logger, subjectId, tenantCode);
        }
        catch (KeycloakOnboardingException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            LogWritebackFailed(logger, ex, subjectId, tenantCode);
            throw new KeycloakOnboardingException("Failed to synchronize trial workspace attributes with Keycloak.", ex);
        }
    }

    public async Task GrantStudyScopeAsync(
        Actor caller,
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        CancellationToken cancellationToken = default)
    {
        if (caller is not { Kind: ActorKind.Person, Id.Length: > 0 } || string.IsNullOrWhiteSpace(studyCode))
        {
            return;
        }

        string trimmedStudy = studyCode.Trim();
        if (string.Equals(trimmedStudy, "*", StringComparison.Ordinal))
        {
            return;
        }

        var config = options.Value;
        if (!IsConfigured(config))
        {
            LogStudyScopeSkipped(logger, caller.Id, trimmedStudy);
            return;
        }

        string baseUrl = config.BaseUrl!.Trim().TrimEnd('/');
        try
        {
            string accessToken = await AcquireAdminTokenAsync(baseUrl, config, cancellationToken).ConfigureAwait(false);
            await AppendUserStudyScopeAsync(baseUrl, config.Realm, accessToken, caller.Id, tenantCode, trimmedStudy, cancellationToken).ConfigureAwait(false);
            LogStudyScopeSynced(logger, caller.Id, trimmedStudy);
        }
        catch (Exception ex) when (ex is KeycloakOnboardingException or HttpRequestException or TaskCanceledException or JsonException)
        {
            LogStudyScopeSyncFailed(logger, ex, caller.Id, trimmedStudy);
        }
    }

    public async Task GrantSiteScopeAsync(
        Actor caller,
        TenantId tenantId,
        string? tenantCode,
        string siteCode,
        CancellationToken cancellationToken = default)
    {
        if (caller is not { Kind: ActorKind.Person, Id.Length: > 0 } || string.IsNullOrWhiteSpace(siteCode))
        {
            return;
        }

        string trimmedSite = siteCode.Trim();
        if (string.Equals(trimmedSite, "*", StringComparison.Ordinal))
        {
            return;
        }

        var config = options.Value;
        if (!IsConfigured(config))
        {
            LogSiteScopeSkipped(logger, caller.Id, trimmedSite);
            return;
        }

        string baseUrl = config.BaseUrl!.Trim().TrimEnd('/');
        try
        {
            string accessToken = await AcquireAdminTokenAsync(baseUrl, config, cancellationToken).ConfigureAwait(false);
            await AppendUserSiteScopeAsync(baseUrl, config.Realm, accessToken, caller.Id, tenantCode, trimmedSite, cancellationToken).ConfigureAwait(false);
            LogSiteScopeSynced(logger, caller.Id, trimmedSite);
        }
        catch (Exception ex) when (ex is KeycloakOnboardingException or HttpRequestException or TaskCanceledException or JsonException)
        {
            LogSiteScopeSyncFailed(logger, ex, caller.Id, trimmedSite);
        }
    }

    private static bool IsConfigured(KeycloakAdminOptions config) =>
        !string.IsNullOrWhiteSpace(config.BaseUrl)
        && Uri.TryCreate(config.BaseUrl.Trim(), UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(config.Realm)
        && !string.IsNullOrWhiteSpace(config.AdminRealm)
        && !string.IsNullOrWhiteSpace(config.ClientId)
        && !string.IsNullOrWhiteSpace(config.AdminUsername)
        && !string.IsNullOrWhiteSpace(config.AdminPassword);

    private async Task<string> AcquireAdminTokenAsync(
        string baseUrl,
        KeycloakAdminOptions config,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseUrl}/realms/{Uri.EscapeDataString(config.AdminRealm)}/protocol/openid-connect/token")
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("grant_type", "password"),
                new KeyValuePair<string, string>("client_id", config.ClientId),
                new KeyValuePair<string, string>("username", config.AdminUsername),
                new KeyValuePair<string, string>("password", config.AdminPassword!),
            ]),
        };

        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak admin token endpoint returned HTTP {(int)response.StatusCode}.");
        }

        var payload = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) as JsonObject;
        string? token = payload?["access_token"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new KeycloakOnboardingException("Keycloak admin token response omitted access_token.");
        }

        return token;
    }

    private async Task UpdateUserTenantAttributesAsync(
        string baseUrl,
        string realm,
        string accessToken,
        string subjectId,
        string tenantCode,
        IReadOnlyList<string> siteCodes,
        IReadOnlyList<string> studyCodes,
        bool preserveExistingTenantScopes,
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

        bool sameTenant = preserveExistingTenantScopes
            && ReadAttributeStrings(attributes, "tenant_id")
                .Any(existing => string.Equals(existing, tenantCode, StringComparison.Ordinal));

        var effectiveSites = MergeExplicitScopeValues(
            sameTenant ? ReadAttributeStrings(attributes, "site_id") : [],
            siteCodes);
        var effectiveStudies = MergeExplicitScopeValues(
            sameTenant ? ReadAttributeStrings(attributes, "study_ids") : [],
            studyCodes);

        attributes["tenant_id"] = new JsonArray(tenantCode);
        WriteOrRemoveScopeAttribute(attributes, "site_id", effectiveSites);
        WriteOrRemoveScopeAttribute(attributes, "study_ids", effectiveStudies);

        using var putRequest = AuthorizedJson(HttpMethod.Put, userUrl, accessToken, user);
        using var putResponse = await httpClient.SendAsync(putRequest, cancellationToken).ConfigureAwait(false);
        if (!putResponse.IsSuccessStatusCode)
        {
            throw new KeycloakOnboardingException($"Keycloak user attribute update returned HTTP {(int)putResponse.StatusCode}.");
        }
    }
}

/// <summary>DI registration for Keycloak trial onboarding and explicit scope writeback.</summary>
public static class KeycloakOnboardingServiceCollectionExtensions
{
    /// <summary>Named <see cref="HttpClient"/> used for Keycloak Admin REST requests.</summary>
    public const string HttpClientName = "KeycloakOnboarding";

    public static IServiceCollection AddKeycloakOnboarding(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(KeycloakAdminOptions.SectionName);
        bool IsSectionConfigured(KeycloakAdminOptions options) =>
            section.Exists() || options.BaseUrl is not null || options.AdminPassword is not null;

        services.AddOptions<KeycloakAdminOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Realm)
                    && !string.IsNullOrWhiteSpace(options.AdminRealm)
                    && !string.IsNullOrWhiteSpace(options.ClientId)
                    && !string.IsNullOrWhiteSpace(options.AdminUsername),
                "KeycloakAdmin Realm, AdminRealm, ClientId, and AdminUsername must not be empty.")
            .Validate(
                options => !IsSectionConfigured(options) || KeycloakAdminOptions.IsValidBaseUrl(options.BaseUrl),
                "KeycloakAdmin:BaseUrl must be an absolute http or https URL when KeycloakAdmin is configured.")
            .Validate(
                options => !IsSectionConfigured(options) || !string.IsNullOrWhiteSpace(options.AdminPassword),
                "KeycloakAdmin:AdminPassword must not be empty when KeycloakAdmin is configured.")
            .ValidateOnStart();
        services.AddHttpClient<HttpKeycloakOnboardingClient>(HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddTransient<IKeycloakOnboardingClient>(sp => sp.GetRequiredService<HttpKeycloakOnboardingClient>());
        services.TryAddTransient<IKernelIdentityScopeSynchronizer>(sp => sp.GetRequiredService<IKeycloakOnboardingClient>());
        return services;
    }
}
