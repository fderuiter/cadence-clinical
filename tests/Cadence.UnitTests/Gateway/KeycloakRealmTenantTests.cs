using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

using Cadence.Apps.Gateway;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Host;
using Cadence.Modules.Intelligence;
using Cadence.Products.Folio.Ecrf;
using Cadence.ToolingCore.OpenApi;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Gateway;

/// <summary>
/// The local Keycloak realm puts each user's tenant in the token the gateway reads it from (#5038). The gateway has no
/// fallback tenant, so a realm user without one could reach no kernel tenant at all.
/// </summary>
public sealed class KeycloakRealmTenantTests
{
    private static JsonElement Realm()
    {
        string path = Path.Combine(OpenApiToolingService.FindRepoRoot(), "docker", "cadence-realm.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    [Fact]
    public void Realm_AllowsSelfRegistrationAndEmailSignIn()
    {
        var realm = Realm();

        realm.GetProperty("registrationAllowed").GetBoolean().Should().BeTrue();
        realm.GetProperty("loginWithEmailAllowed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void WebClient_MapsTheTenantAttributeIntoTheAccessToken()
    {
        var web = Realm().GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "cadence-web");

        var tenant = web.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("name").GetString() == "tenant").GetProperty("config");

        tenant.GetProperty("user.attribute").GetString().Should().Be("tenant_id");
        tenant.GetProperty("claim.name").GetString().Should().Be("tenant_id");
        tenant.GetProperty("access.token.claim").GetString().Should().Be("true");
    }

    /// <summary>The web client carries the caller's study assignments, which study-scoped routes need (ADR-2516).</summary>
    [Fact]
    public void WebClient_MapsTheStudyAssignmentsIntoTheAccessToken()
    {
        var web = Realm().GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "cadence-web");

        var studies = web.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("name").GetString() == "study assignments").GetProperty("config");

        studies.GetProperty("user.attribute").GetString().Should().Be("study_ids");
        studies.GetProperty("claim.name").GetString().Should().Be("study_ids");
        studies.GetProperty("multivalued").GetString().Should().Be("true");
        studies.GetProperty("access.token.claim").GetString().Should().Be("true");
    }

    /// <summary>
    /// Every realm user has a fixed, unique subject id, so the kernel host's demo seed can grant them by the subject the
    /// gateway forwards (ADR-2543, #5452); without one, Keycloak generates a new id on every import.
    /// </summary>
    [Fact]
    public void EveryRealmUser_HasAFixedSubjectId()
    {
        var ids = Realm().GetProperty("users").EnumerateArray()
            .Select(u => u.TryGetProperty("id", out var id) ? id.GetString() : null)
            .ToList();

        ids.Should().NotBeEmpty().And.OnlyHaveUniqueItems();
        ids.Should().AllSatisfy(id => System.Guid.TryParse(id, out var _).Should().BeTrue($"'{id}' is a subject id"));
    }

    [Fact]
    public void EveryRealmUser_HasATenant()
    {
        var users = Realm().GetProperty("users").EnumerateArray().ToList();

        users.Should().NotBeEmpty();
        users.Where(u => TenantOf(u) is null).Select(u => u.GetProperty("username").GetString()).Should().BeEmpty();
    }

    [Fact]
    public void WebClient_MapsTheSiteAssignmentsIntoTheAccessToken()
    {
        var web = Realm().GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "cadence-web");

        var sites = web.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("name").GetString() == "site assignments").GetProperty("config");

        sites.GetProperty("user.attribute").GetString().Should().Be("site_id");
        sites.GetProperty("claim.name").GetString().Should().Be("site_id");
        sites.GetProperty("multivalued").GetString().Should().Be("true");
        sites.GetProperty("access.token.claim").GetString().Should().Be("true");
    }

    [Fact]
    public void Realm_SeedsDeterministicSubjectAccountWithScopedAttributes()
    {
        var subject = Realm().GetProperty("users").EnumerateArray()
            .Single(u => u.GetProperty("username").GetString() == "subject.site101");

        subject.GetProperty("enabled").GetBoolean().Should().BeTrue();
        System.Guid.TryParse(subject.GetProperty("id").GetString(), out _).Should().BeTrue();

        var roles = subject.GetProperty("realmRoles").EnumerateArray().Select(r => r.GetString()).ToList();
        roles.Should().Equal("Subject");

        var credentials = subject.GetProperty("credentials").EnumerateArray().ToList();
        credentials.Should().ContainSingle(c =>
            c.GetProperty("type").GetString() == "password"
            && !string.IsNullOrEmpty(c.GetProperty("value").GetString())
            && !c.GetProperty("temporary").GetBoolean());

        var attributes = subject.GetProperty("attributes");
        AttributeValues(attributes, "tenant_id").Should().Equal("cadence-local");
        AttributeValues(attributes, "study_ids").Should().Equal("CADENCE-101");
        AttributeValues(attributes, "site_id").Should().Equal("SITE-101");
    }

    [Fact]
    public void ParticipantClient_IsDedicatedToSubjectPortalAndIsolatedFromStaffWebClient()
    {
        var clients = Realm().GetProperty("clients").EnumerateArray().ToList();
        var web = clients.Single(c => c.GetProperty("clientId").GetString() == "cadence-web");
        var webRedirects = web.GetProperty("redirectUris").EnumerateArray().Select(u => u.GetString()!).ToList();
        webRedirects.Should().NotContain(uri => uri.Contains("5174", System.StringComparison.Ordinal));

        var participant = clients.Single(c => c.GetProperty("clientId").GetString() == "cadence-participant");
        participant.GetProperty("publicClient").GetBoolean().Should().BeTrue();
        var participantRedirects = participant.GetProperty("redirectUris").EnumerateArray().Select(u => u.GetString()!).ToList();
        participantRedirects.Should().Contain(["http://localhost:5174/subject-portal/*", "http://localhost:5174/*"]);

        var audienceMapper = participant.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("protocolMapper").GetString() == "oidc-audience-mapper")
            .GetProperty("config");
        audienceMapper.GetProperty("included.custom.audience").GetString().Should().Be("cadence-beacon-portal");
    }

    /// <summary>
    /// Every client description in <c>docker/cadence-realm.json</c> must stay within Keycloak's
    /// <c>CLIENT.DESCRIPTION VARCHAR(255)</c> column limit so realm import cannot fail with SQLState 22001.
    /// </summary>
    [Fact]
    public void EveryRealmClient_DescriptionFitsKeycloakVarchar255Limit()
    {
        var clients = Realm().GetProperty("clients").EnumerateArray().ToList();
        clients.Should().NotBeEmpty();

        foreach (var client in clients)
        {
            string clientId = client.GetProperty("clientId").GetString()!;
            if (client.TryGetProperty("description", out var descriptionElement)
                && descriptionElement.ValueKind == JsonValueKind.String)
            {
                string description = descriptionElement.GetString()!;
                description.Length.Should().BeLessThanOrEqualTo(
                    255,
                    $"Keycloak CLIENT.DESCRIPTION is VARCHAR(255) and rejects longer descriptions for client '{clientId}'");
            }
        }
    }

    [Fact]
    public void WebClient_MapsTheUnblindedAccessAttributeIntoTheAccessToken()
    {
        var web = Realm().GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "cadence-web");

        var mapper = web.GetProperty("protocolMappers").EnumerateArray()
            .Single(m => m.GetProperty("config").TryGetProperty("claim.name", out var claim) && claim.GetString() == "unblinded_access")
            .GetProperty("config");

        mapper.GetProperty("user.attribute").GetString().Should().Be("unblinded_access");
        mapper.GetProperty("claim.name").GetString().Should().Be("unblinded_access");
        mapper.GetProperty("access.token.claim").GetString().Should().Be("true");
    }

    [Fact]
    public void Realm_ProvisionsRtsmRolesTwoStatisticiansPharmacistAndPrincipalInvestigator()
    {
        var realm = Realm();
        var roleNames = realm.GetProperty("roles").GetProperty("realm").EnumerateArray()
            .Select(r => r.GetProperty("name").GetString()!)
            .ToList();

        roleNames.Should().Contain(["unblinded_statistician", "pharmacist", "Principal Investigator", "authorized_er_physician"]);

        var users = realm.GetProperty("users").EnumerateArray().ToList();
        var statisticians = users
            .Where(u => u.GetProperty("realmRoles").EnumerateArray().Any(r => r.GetString() == "unblinded_statistician"))
            .ToList();
        statisticians.Should().HaveCountGreaterThanOrEqualTo(2, "scheme approval requires a second unblinded statistician");
        statisticians.Select(u => u.GetProperty("username").GetString()).Should().OnlyHaveUniqueItems();
        foreach (var stat in statisticians)
        {
            AttributeValues(stat.GetProperty("attributes"), "unblinded_access").Should().Equal("true");
        }

        var pharmacist = users.Single(u => u.GetProperty("realmRoles").EnumerateArray().Any(r => r.GetString() == "pharmacist"));
        AttributeValues(pharmacist.GetProperty("attributes"), "unblinded_access").Should().Equal("true");
        AttributeValues(pharmacist.GetProperty("attributes"), "site_id").Should().Equal("SITE-101");

        var pi = users.Single(u => u.GetProperty("username").GetString() == "pi.site101");
        pi.GetProperty("realmRoles").EnumerateArray().Select(r => r.GetString()).Should().Contain("Principal Investigator");
        pi.GetProperty("attributes").TryGetProperty("unblinded_access", out _).Should().BeFalse(
            "the Principal Investigator remains blinded by default and sees arms only after emergency unblinding");
    }

    [Fact]
    public void Realm_UserProfileLocksTenantStudyAndSiteAttributesToAdminEditOnly()
    {
        var provider = Realm()
            .GetProperty("components")
            .GetProperty("org.keycloak.userprofile.UserProfileProvider")
            .EnumerateArray()
            .Single();

        string rawConfig = provider
            .GetProperty("config")
            .GetProperty("kc.user.profile.config")[0]
            .GetString()!;

        using var profileDoc = JsonDocument.Parse(rawConfig);
        var root = profileDoc.RootElement;

        if (root.TryGetProperty("unmanagedAttributePolicy", out var unmanaged))
        {
            unmanaged.GetString().Should().NotBe("ENABLED");
        }

        var attrsByName = root.GetProperty("attributes")
            .EnumerateArray()
            .ToDictionary(a => a.GetProperty("name").GetString()!, a => a);

        foreach (string protectedAttr in new[] { "tenant_id", "study_ids", "site_id", "unblinded_access" })
        {
            attrsByName.Should().ContainKey(protectedAttr);
            var editRoles = attrsByName[protectedAttr]
                .GetProperty("permissions")
                .GetProperty("edit")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToList();
            editRoles.Should().Equal("admin");
            editRoles.Should().NotContain("user");
        }
    }

    [Fact]
    public void DemoSeed_DeclaresOnlyRegisteredKernelCapabilities()
    {
        var catalog = new KernelCommandCatalog([
            typeof(ICommand).Assembly,
            typeof(FolioEcrfModule).Assembly,
            typeof(IntelligenceModule).Assembly,
        ]);
        var registered = catalog.Capabilities.Select(c => c.Token).ToHashSet(System.StringComparer.Ordinal);

        DevelopmentDemoData.SeederCapabilities.Should().NotBeEmpty().And.BeSubsetOf(registered);
        DevelopmentDemoData.ModuleServiceAccounts.SelectMany(m => m.Capabilities).Should().NotBeEmpty().And.BeSubsetOf(registered);
        DevelopmentDemoData.Seed.Roles.SelectMany(r => r.Capabilities).Should().NotBeEmpty().And.BeSubsetOf(registered);
    }

    [Fact]
    public void EveryPrivilegedSeededUser_HasATotpCredentialAndSubjectRemainsUnchanged()
    {
        var users = Realm().GetProperty("users").EnumerateArray().ToList();
        users.Should().NotBeEmpty();

        var privilegedUsers = users
            .Where(u => GatewaySessionPolicyMiddleware.IsPrivilegedRoleSet(RealmRolesOf(u)))
            .ToList();
        privilegedUsers.Should().NotBeEmpty();

        foreach (var user in privilegedUsers)
        {
            string username = user.GetProperty("username").GetString()!;
            var otpCredentials = user.GetProperty("credentials").EnumerateArray()
                .Where(c => c.GetProperty("type").GetString() == "otp")
                .ToList();

            otpCredentials.Should().ContainSingle(
                $"privileged seeded user '{username}' must carry a TOTP credential for local MFA");

            var otp = otpCredentials[0];
            using var secretDoc = JsonDocument.Parse(otp.GetProperty("secretData").GetString()!);
            secretDoc.RootElement.GetProperty("value").GetString().Should().NotBeNullOrWhiteSpace(
                $"privileged seeded user '{username}' must have a non-empty TOTP secret");

            using var credentialDoc = JsonDocument.Parse(otp.GetProperty("credentialData").GetString()!);
            var credRoot = credentialDoc.RootElement;
            credRoot.GetProperty("subType").GetString().Should().Be("totp");
            credRoot.GetProperty("digits").GetInt32().Should().Be(6);
            credRoot.GetProperty("period").GetInt32().Should().Be(30);
            credRoot.GetProperty("algorithm").GetString().Should().Be("HmacSHA1");
        }

        var subject = users.Single(u => u.GetProperty("username").GetString() == "subject.site101");
        GatewaySessionPolicyMiddleware.IsPrivilegedRoleSet(RealmRolesOf(subject)).Should().BeFalse();
        subject.GetProperty("credentials").EnumerateArray()
            .Should().NotContain(
                c => c.GetProperty("type").GetString() == "otp",
                "subject.site101 is a non-privileged participant account and must remain unchanged");
    }

    [Fact]
    public void WebClient_UsesKeycloakAmrMapperWithNoHardcodedOrAttributeAmrMapper()
    {
        var web = Realm().GetProperty("clients").EnumerateArray()
            .Single(c => c.GetProperty("clientId").GetString() == "cadence-web");
        var mappers = web.GetProperty("protocolMappers").EnumerateArray().ToList();

        var amrMappers = mappers
            .Where(m => m.GetProperty("protocolMapper").GetString() == "oidc-amr-mapper")
            .ToList();
        amrMappers.Should().ContainSingle("cadence-web must emit amr via Keycloak's native oidc-amr-mapper");

        var amrConfig = amrMappers[0].GetProperty("config");
        amrConfig.GetProperty("access.token.claim").GetString().Should().Be("true");

        var forbiddenAmrMappers = mappers
            .Where(m => m.GetProperty("protocolMapper").GetString() != "oidc-amr-mapper")
            .Where(m =>
                (m.TryGetProperty("config", out var cfg)
                 && cfg.TryGetProperty("claim.name", out var claimName)
                 && string.Equals(claimName.GetString(), "amr", System.StringComparison.OrdinalIgnoreCase))
                || string.Equals(m.GetProperty("name").GetString(), "amr", System.StringComparison.OrdinalIgnoreCase))
            .ToList();

        forbiddenAmrMappers.Should().BeEmpty(
            "amr must never be populated by a hardcoded claim mapper, script mapper, or user-attribute mapper");
    }

    [Fact]
    public void WebClient_RequiresTotpInCustomBrowserFlowWithAmrMaxAgeWithinGatewayCeiling()
    {
        var realm = Realm();
        var web = realm.GetProperty("clients").EnumerateArray()
            .Single(c => c.GetProperty("clientId").GetString() == "cadence-web");

        string browserFlowId = web
            .GetProperty("authenticationFlowBindingOverrides")
            .GetProperty("browser")
            .GetString()!;
        browserFlowId.Should().NotBeNullOrWhiteSpace();

        var flows = realm.GetProperty("authenticationFlows").EnumerateArray().ToList();
        var customBrowserFlow = flows.Single(f =>
            f.TryGetProperty("id", out var id) && id.GetString() == browserFlowId);
        customBrowserFlow.GetProperty("topLevel").GetBoolean().Should().BeTrue();

        var formsAlias = customBrowserFlow.GetProperty("authenticationExecutions").EnumerateArray()
            .Single(e => e.TryGetProperty("authenticatorFlow", out var isFlow) && isFlow.GetBoolean())
            .GetProperty("flowAlias")
            .GetString()!;

        var formsFlow = flows.Single(f => f.GetProperty("alias").GetString() == formsAlias);
        var formsExecutions = formsFlow.GetProperty("authenticationExecutions").EnumerateArray().ToList();

        formsExecutions.Should().ContainSingle(e =>
            GetStringPropertyOrNull(e, "authenticator") == "auth-username-password-form"
            && e.GetProperty("requirement").GetString() == "REQUIRED");

        var otpExecution = formsExecutions.Single(e =>
            GetStringPropertyOrNull(e, "authenticator") == "auth-otp-form");
        otpExecution.GetProperty("requirement").GetString().Should().Be("REQUIRED");

        string otpConfigAlias = otpExecution.GetProperty("authenticatorConfig").GetString()!;
        var otpConfig = realm.GetProperty("authenticatorConfig").EnumerateArray()
            .Single(c => c.GetProperty("alias").GetString() == otpConfigAlias)
            .GetProperty("config");

        otpConfig.GetProperty("default.reference.value").GetString().Should().Be("otp");

        int maxAgeSeconds = int.Parse(
            otpConfig.GetProperty("default.reference.maxAge").GetString()!,
            CultureInfo.InvariantCulture);
        maxAgeSeconds.Should().BeGreaterThan(
            (int)GatewaySessionPolicyMiddleware.MaxAccessTokenLifetime.TotalSeconds,
            "AMR reference must survive a token refresh after the 5-minute access token expires");
        maxAgeSeconds.Should().BeLessThanOrEqualTo(
            (int)GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration.TotalSeconds,
            "AMR reference must not outlast the gateway's 8-hour privileged session ceiling");

        realm.TryGetProperty("directGrantFlow", out _).Should().BeFalse();
        realm.TryGetProperty("registrationFlow", out _).Should().BeFalse();
        realm.TryGetProperty("resetCredentialsFlow", out _).Should().BeFalse();
    }

    private static string? GetStringPropertyOrNull(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string[] RealmRolesOf(JsonElement user) =>
        [.. user.GetProperty("realmRoles").EnumerateArray().Select(r => r.GetString()!)];

    private static string[] AttributeValues(JsonElement attributes, string name) =>
        [.. attributes.GetProperty(name).EnumerateArray().Select(v => v.GetString()!)];

    private static string? TenantOf(JsonElement user) =>
        user.TryGetProperty("attributes", out var attributes)
        && attributes.TryGetProperty("tenant_id", out var tenant)
        && tenant.GetArrayLength() == 1
        && tenant[0].GetString() is { } code
        && !string.IsNullOrWhiteSpace(code)
            ? code
            : null;
}
