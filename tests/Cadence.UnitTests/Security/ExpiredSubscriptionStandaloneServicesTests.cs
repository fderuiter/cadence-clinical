using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Verifies across standalone and kernel clinical services that a gateway-signed expired tenant identity
/// (<c>X-Tenant-Read-Only: true</c>) is refused on mutating clinical endpoints — including all ten non-closeout
/// 21 CFR Part 11 step-up signature endpoints (<see cref="ElectronicSignatureRequired"/>) — with
/// <c>403 K.Subscription.Expired</c> before consuming <c>X-Sig-Token</c>, while preserving GET reads, regulated exports
/// (<c>POST /api/v1/etmf/documents/export</c>), and closeout routes marked with <see cref="AllowExpiredTenantWriteMetadata"/>,
/// and enforces <c>ProductFamilies</c> and <c>SubscriptionScoping</c> across all 20 backend surfaces.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ExpiredSubscriptionStandaloneServicesTests
{
    private const string ProbeHeader = "X-Expiry-Guard-Probe";

    public static TheoryData<string> StandaloneClinicalHosts => new(
        "platform-host",
        "ctms",
        "etmf",
        "econsent",
        "safety",
        "payments",
        "tickets");

    [Theory(DisplayName = "StandaloneClinicalService_BlocksMutationsWhenTenantReadOnly_AndExemptsReadsAndExports")]
    [MemberData(nameof(StandaloneClinicalHosts))]
    public async Task StandaloneClinicalServiceBlocksMutationsWhenTenantReadOnlyAndExemptsReadsAndExports(string host)
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantResolver = new DeterministicTenantCodeResolver();

        await using var booted = ServiceHosts.All[host](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
            foreach (var existing in services.Where(d => d.ServiceType == typeof(ISigTokenUseStore)).ToList())
            {
                services.Remove(existing);
            }

            services.AddSingleton<ISigTokenUseStore, ProbeSigTokenUseStore>();
            services.AddSingleton<IAuthorizationMiddlewareResultHandler, ExpiryProbeResultHandler>();
        });

        var endpoints = booted.Endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .ToList();

        endpoints.Should().NotBeEmpty();

        using var client = booted.CreateUnsignedClient();
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;

        int blockedMutationsChecked = 0;
        int safeReadsChecked = 0;
        int exemptMutationsChecked = 0;
        int declaredSafeReads = 0;

        foreach (var endpoint in endpoints)
        {
            string? permission = ExtractFirstPermission(endpoint);
            string? capability = endpoint.Metadata.GetMetadata<GxPCapabilityMetadata>()?.Capability;
            if (permission is null && capability is null)
            {
                continue;
            }

            string method = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Get;
            string url = MaterializeRoute(endpoint.RoutePattern);
            bool isSafeRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
            if (isSafeRead)
            {
                declaredSafeReads++;
            }

            var caller = (permission is not null
                ? CallerHolding(permission)
                : TestSecurityContext.Identity($"holder-{capability}", "Sponsor Admin")) with
            {
                TenantId = "expired-standalone-tenant",
                StudyIds = ["*"],
                SiteIds = ["SITE-101"],
                TenantReadOnly = true,
            };

            bool isRegulatedExport = string.Equals(permission, "etmf_document:export", StringComparison.Ordinal);
            bool isExplicitAllow = endpoint.Metadata.GetMetadata<AllowExpiredTenantWriteMetadata>() is not null;

            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            request.Headers.Add(ProbeHeader, "1");
            var signedCaller = isSafeRead
                ? caller
                : caller with { ChangeReason = "Automated standalone expiry guard verification" };
            foreach (var (key, value) in signedCaller.ToSignedHeaders(now, secret))
            {
                request.Headers.TryAddWithoutValidation(key, value);
            }

            if (!isSafeRead)
            {
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(request, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (!isSafeRead && !isRegulatedExport && !isExplicitAllow)
            {
                response.StatusCode.Should().Be(
                    HttpStatusCode.Forbidden,
                    $"{host} {method} {url} must refuse mutating requests when TenantReadOnly is true");
                using var problem = JsonDocument.Parse(body);
                problem.RootElement.GetProperty("code").GetString().Should().Be(
                    ExpiredSubscriptionWriteGuardMiddleware.SubscriptionExpiredCode,
                    $"{host} {method} {url} must return K.Subscription.Expired");
                blockedMutationsChecked++;
            }
            else
            {
                response.StatusCode.Should().Be(
                    HttpStatusCode.NoContent,
                    $"{host} {method} {url} is exempt from ExpiredSubscriptionWriteGuardMiddleware and must pass through to the endpoint");
                if (isSafeRead)
                {
                    safeReadsChecked++;
                }
                else
                {
                    exemptMutationsChecked++;
                }
            }
        }

        blockedMutationsChecked.Should().BeGreaterThan(0, $"standalone clinical host '{host}' has mutating clinical routes that must be guarded");
        safeReadsChecked.Should().Be(declaredSafeReads, $"all {declaredSafeReads} declared read routes on '{host}' must remain open");
        if (string.Equals(host, "etmf", StringComparison.Ordinal))
        {
            exemptMutationsChecked.Should().BeGreaterThan(0, "etmf POST /api/v1/etmf/documents/export must be verified as exempt");
        }
    }

    [Fact(DisplayName = "StandaloneStepUpSignatureEndpoint_RefusesExpiredTenantBeforeConsumingSigToken")]
    public async Task StandaloneStepUpSignatureEndpointRefusesExpiredTenantBeforeConsumingSigToken()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantResolver = new DeterministicTenantCodeResolver();
        var sigTokenStore = new CountingSigTokenUseStore();

        await using var booted = ServiceHosts.All["econsent"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
            foreach (var existing in services.Where(d => d.ServiceType == typeof(ISigTokenUseStore)).ToList())
            {
                services.Remove(existing);
            }

            services.AddSingleton<ISigTokenUseStore>(sigTokenStore);
        });

        var signEndpoint = booted.Endpoints.First(e =>
            e.Metadata.GetMetadata<ElectronicSignatureRequired>() is not null
            && ExtractFirstPermission(e) is not null);
        string permission = ExtractFirstPermission(signEndpoint)!;
        string method = signEndpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Post;
        string url = MaterializeRoute(signEndpoint.RoutePattern);

        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        string sigToken = TestSecurityContext.CreateSigToken(
            userId: $"holder-{permission}",
            action: url,
            semanticAction: "econsent.sign",
            issuedAt: now);

        var caller = CallerHolding(permission) with
        {
            TenantId = "expired-standalone-tenant",
            StudyIds = ["*"],
            SiteIds = ["SITE-101"],
            TenantReadOnly = true,
            ChangeReason = "Attempt eConsent signature on expired workspace",
            SigToken = sigToken,
        };

        using var client = booted.CreateUnsignedClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        foreach (var (key, value) in caller.ToSignedHeaders(now, secret))
        {
            request.Headers.TryAddWithoutValidation(key, value);
        }

        using var response = await client.SendAsync(request, ct);
        string body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, body);
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().Should().Be(ExpiredSubscriptionWriteGuardMiddleware.SubscriptionExpiredCode);
        sigTokenStore.ConsumeCalls.Should().Be(0, "ExpiredSubscriptionWriteGuardMiddleware must refuse before ElectronicSignatureEndpointFilter consumes the single-use X-Sig-Token");
    }

    [Fact(DisplayName = "StandaloneService_RejectsClientTamperedTenantReadOnlyHeader_With401")]
    public async Task StandaloneServiceRejectsClientTamperedTenantReadOnlyHeaderWith401()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantResolver = new DeterministicTenantCodeResolver();
        await using var booted = ServiceHosts.All["ctms"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
        });

        var postEndpoint = booted.Endpoints.First(e =>
            ExtractFirstPermission(e) is not null
            && (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(HttpMethods.Post) ?? false));
        string permission = ExtractFirstPermission(postEndpoint)!;
        string url = MaterializeRoute(postEndpoint.RoutePattern);

        var expiredCaller = CallerHolding(permission) with
        {
            TenantId = "expired-standalone-tenant",
            StudyIds = ["*"],
            TenantReadOnly = true,
        };

        using var unsignedClient = booted.CreateUnsignedClient();
        var signedHeaders = expiredCaller.ToSignedHeaders(
            Cadence.Kernel.Time.SystemClock.Instance.UtcNow,
            GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret));

        using var tampered = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        foreach (var (key, value) in signedHeaders)
        {
            tampered.Headers.TryAddWithoutValidation(
                key,
                string.Equals(key, GatewayHeaders.TenantReadOnly, StringComparison.OrdinalIgnoreCase) ? "false" : value);
        }

        using var response = await unsignedClient.SendAsync(tampered, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact(DisplayName = "AllTenNonCloseoutElectronicSignatureRoutes_RefuseExpiredTenantBeforeConsumingSigToken")]
    public async Task AllTenNonCloseoutElectronicSignatureRoutesRefuseExpiredTenantBeforeConsumingSigToken()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;

        var verifiedStandaloneSignatureRoutes = new List<string>();
        int kernelSignatureRoutesVerified = 0;
        int closeoutSignatureRoutesFound = 0;
        int readExportSignatureRoutesFound = 0;

        foreach (var (host, boot) in ServiceHosts.All)
        {
            var tenantResolver = new DeterministicTenantCodeResolver();
            var sigTokenStore = new CountingSigTokenUseStore();

            await using var booted = boot(services =>
            {
                CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
                foreach (var existing in services.Where(d => d.ServiceType == typeof(ISigTokenUseStore)).ToList())
                {
                    services.Remove(existing);
                }

                services.AddSingleton<ISigTokenUseStore>(sigTokenStore);
            });

            var sigEndpoints = booted.Endpoints
                .Where(e => e.Metadata.GetMetadata<ElectronicSignatureRequired>() is not null)
                .ToList();

            if (sigEndpoints.Count == 0)
            {
                continue;
            }

            using var client = booted.CreateUnsignedClient();
            foreach (var sigEndpoint in sigEndpoints)
            {
                if (sigEndpoint.Metadata.GetMetadata<AllowExpiredTenantWriteMetadata>() is not null)
                {
                    closeoutSignatureRoutesFound++;
                    continue;
                }

                string method = sigEndpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Post;
                if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
                {
                    readExportSignatureRoutesFound++;
                    continue;
                }

                string? permission = ExtractFirstPermission(sigEndpoint);
                GatewayIdentity baseCaller = permission is not null
                    ? CallerHolding(permission)
                    : TestSecurityContext.Identity("holder-kernel-sig", "Sponsor Admin");

                string url = MaterializeRoute(sigEndpoint.RoutePattern);
                string sigToken = TestSecurityContext.CreateSigToken(
                    userId: baseCaller.UserId,
                    action: url,
                    semanticAction: $"{host}.sign",
                    issuedAt: now);

                var expiredCaller = baseCaller with
                {
                    TenantId = "expired-esig-tenant",
                    StudyIds = ["*"],
                    SiteIds = ["SITE-101"],
                    TenantReadOnly = true,
                    ProductFamilies = TestSecurityContext.AllProductFamilies,
                    ChangeReason = "Verify expired tenant step-up signature block",
                    SigToken = sigToken,
                };

                int beforeConsume = sigTokenStore.ConsumeCalls;
                using var request = new HttpRequestMessage(new HttpMethod(method), url)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
                request.Headers.TryAddWithoutValidation("Idempotency-Key", $"esig-exp-{verifiedStandaloneSignatureRoutes.Count + kernelSignatureRoutesVerified}");
                foreach (var (key, value) in expiredCaller.ToSignedHeaders(now, secret))
                {
                    request.Headers.TryAddWithoutValidation(key, value);
                }

                using var response = await client.SendAsync(request, ct);
                string body = await response.Content.ReadAsStringAsync(ct);

                response.StatusCode.Should().Be(
                    HttpStatusCode.Forbidden,
                    $"{host} {method} {url} must refuse expired tenants with 403 before consuming X-Sig-Token. Body: {body}");
                using var problem = JsonDocument.Parse(body);
                problem.RootElement.GetProperty("code").GetString().Should().Be(
                    ExpiredSubscriptionWriteGuardMiddleware.SubscriptionExpiredCode,
                    $"{host} {method} {url} must return K.Subscription.Expired");
                sigTokenStore.ConsumeCalls.Should().Be(
                    beforeConsume,
                    $"{host} {method} {url} must not consume X-Sig-Token when workspace is expired");

                if (string.Equals(host, "kernel", StringComparison.Ordinal))
                {
                    kernelSignatureRoutesVerified++;
                }
                else
                {
                    string rawRoute = sigEndpoint.RoutePattern.RawText ?? url;
                    verifiedStandaloneSignatureRoutes.Add($"{host} {method} {rawRoute}");
                }
            }
        }

        verifiedStandaloneSignatureRoutes.Should().Contain(
            "platform-host POST /api/v1/blueprint/compilations/{buildId:guid}/promote",
            "Blueprint Part 11 Kernel promotion endpoint must be explicitly verified to refuse expired tenants with 403 K.Subscription.Expired before consuming X-Sig-Token");
        verifiedStandaloneSignatureRoutes.Should().Contain(
            "platform-host POST /api/v1/atlas/monitoring/visits/{visitId:guid}/report",
            "Atlas Part 11 monitoring report filing endpoint must be explicitly verified to refuse expired tenants with 403 K.Subscription.Expired before consuming X-Sig-Token");
        verifiedStandaloneSignatureRoutes.Should().HaveCount(
            43,
            "all 43 mutating standalone ElectronicSignatureRequired clinical routes across ctms, econsent, etmf, platform-host (including Blueprint promotion POST /api/v1/blueprint/compilations/{buildId:guid}/promote and Atlas monitoring report filing POST /api/v1/atlas/monitoring/visits/{visitId:guid}/report), imaging, interop, knowledge, payments, safety, and tickets must be verified");
        readExportSignatureRoutesFound.Should().Be(
            1,
            "ctms GET /api/v1/ctms/doa/sites/{site_id}/export-pdf is a safe-read inspection export preserved for expired tenants under PRD-SYS-053");
        kernelSignatureRoutesVerified.Should().Be(
            9,
            "kernel non-closeout ElectronicSignatureRequired routes (artifact-versions/{artifactVersionRef}/review, library-items/{itemRef}/approve, protocol-versions/{versionRef}/approve, protocol-versions/{versionRef}/withdraw, studies/{studyRef}/withdraw, validation/findings/{findingRef}/accept, validation/findings/{findingRef}/explain, proposals/{proposalRef}/approval, and ai/tasks/{key}/versions/{version}/qualification) must all be verified");
        closeoutSignatureRoutesFound.Should().Be(
            3,
            "only the three closeout signature routes (form closeout signature + lock apply + lock release) carry AllowExpiredTenantWriteMetadata");
    }

    [Fact(DisplayName = "AllTwentyBackendSurfaces_EnforceProductFamiliesAndSubscriptionScopingCaps")]
    public async Task AllTwentyBackendSurfacesEnforceProductFamiliesAndSubscriptionScopingCaps()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;
        var tightScoping = new TenantScopingCaps("Phase II", 12, ["US"], 1, 25, 1);

        var productFamilySurfacesVerified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scopingSurfacesVerified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (host, boot) in ServiceHosts.All)
        {
            var tenantResolver = new DeterministicTenantCodeResolver();
            await using var booted = boot(services =>
            {
                CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
                services.AddSingleton<IAuthorizationMiddlewareResultHandler, ExpiryProbeResultHandler>();
            });

            using var client = booted.CreateUnsignedClient();
            var candidates = booted.Endpoints
                .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
                .ToList();

            foreach (var endpoint in candidates)
            {
                string method = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Get;
                string url = MaterializeRoute(endpoint.RoutePattern);
                string? surface = ExtractApiV1Surface(url);
                if (surface is null)
                {
                    continue;
                }

                string? permission = ExtractFirstPermission(endpoint);
                GatewayIdentity baseCaller = permission is not null
                    ? CallerHolding(permission)
                    : TestSecurityContext.Identity($"holder-{surface}", "Sponsor Admin");

                // 1. Verify ProductFamilyGuardMiddleware on the first module-gated route of each surface.
                if (!productFamilySurfacesVerified.Contains(surface)
                    && endpoint.Metadata.GetMetadata<AllowBaselineProductFamilyMetadata>() is null
                    && ProductFamilyGuardMiddleware.ResolveRequiredFamilies(url, method) is { Count: > 0 })
                {
                    var unentitledCaller = baseCaller with
                    {
                        TenantId = "unentitled-surface-tenant",
                        StudyIds = ["*"],
                        SiteIds = ["SITE-101"],
                        ProductFamilies = [],
                        ChangeReason = HttpMethods.IsGet(method) ? null : "Verify product family enforcement",
                    };

                    using var unentitledReq = new HttpRequestMessage(new HttpMethod(method), url);
                    if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
                    {
                        unentitledReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                    }

                    foreach (var (key, value) in unentitledCaller.ToSignedHeaders(now, secret))
                    {
                        unentitledReq.Headers.TryAddWithoutValidation(key, value);
                    }

                    using var unentitledRes = await client.SendAsync(unentitledReq, ct);
                    string body = await unentitledRes.Content.ReadAsStringAsync(ct);
                    unentitledRes.StatusCode.Should().Be(
                        HttpStatusCode.Forbidden,
                        $"surface '{surface}' ({host} {method} {url}) must reject unentitled ProductFamilies with 403. Body: {body}");
                    using var problem = JsonDocument.Parse(body);
                    problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ProductFamilyNotEntitled");
                    productFamilySurfacesVerified.Add(surface);
                }

                // 2. Verify SubscriptionScopingGuardMiddleware on the first mutating non-exempt route of each surface.
                bool isMutating = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
                bool isScopingExempt = endpoint.Metadata.GetMetadata<AllowBaselineProductFamilyMetadata>() is not null
                    || endpoint.Metadata.GetMetadata<AllowExpiredTenantWriteMetadata>() is not null
                    || string.Equals(permission, "etmf_document:export", StringComparison.Ordinal)
                    || url.StartsWith("/api/v1/kernel/entitlements", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("/api/v1/kernel/locks", StringComparison.OrdinalIgnoreCase);

                if (isMutating && !isScopingExempt && !scopingSurfacesVerified.Contains(surface))
                {
                    var outOfScopeCaller = baseCaller with
                    {
                        TenantId = "scoped-surface-tenant",
                        StudyIds = ["*"],
                        SiteIds = ["SITE-101"],
                        ProductFamilies = TestSecurityContext.AllProductFamilies,
                        TenantScoping = tightScoping,
                        ChangeReason = "Verify subscription scoping cap enforcement",
                    };

                    using var scopedReq = new HttpRequestMessage(new HttpMethod(method), url)
                    {
                        Content = new StringContent("""{"country":"JP"}""", Encoding.UTF8, "application/json"),
                    };
                    scopedReq.Headers.Add(ProbeHeader, "1");
                    foreach (var (key, value) in outOfScopeCaller.ToSignedHeaders(now, secret))
                    {
                        scopedReq.Headers.TryAddWithoutValidation(key, value);
                    }

                    using var scopedRes = await client.SendAsync(scopedReq, ct);
                    string body = await scopedRes.Content.ReadAsStringAsync(ct);
                    scopedRes.StatusCode.Should().Be(
                        HttpStatusCode.Forbidden,
                        $"surface '{surface}' ({host} {method} {url}) must reject exceeded SubscriptionScoping caps with 403. Body: {body}");
                    using var problem = JsonDocument.Parse(body);
                    problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
                    scopingSurfacesVerified.Add(surface);
                }
            }
        }

        // Also verify middleware resolution & guard execution on hosts whose surface maps only status/read routes (eisf, fileshare, org, quality, knowledge),
        // completing all 20 backend surfaces in ServiceTopology.
        foreach ((string hostKey, string surface) in new[]
        {
            ("eisf", "eisf"),
            ("fileshare", "fileshare"),
            ("org", "org"),
            ("quality", "quality"),
            ("knowledge", "knowledge"),
        })
        {
            ServiceHosts.All.Should().ContainKey(hostKey);
            await using var booted = ServiceHosts.All[hostKey](services =>
            {
                CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, new DeterministicTenantCodeResolver());
            });

            var familyGuard = booted.Services.GetRequiredService<ProductFamilyGuardMiddleware>();
            var scopingGuard = booted.Services.GetRequiredService<SubscriptionScopingGuardMiddleware>();
            ProductFamilyGuardMiddleware.ResolveRequiredFamilies($"/api/v1/{surface}/items", HttpMethods.Post)
                .Should().NotBeNullOrEmpty();

            var unentitledCtx = new DefaultHttpContext();
            unentitledCtx.Request.Method = HttpMethods.Post;
            unentitledCtx.Request.Path = $"/api/v1/{surface}/items";
            unentitledCtx.Response.Body = new System.IO.MemoryStream();
            unentitledCtx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
            {
                UserId = $"holder-{surface}",
                TenantId = "unentitled-surface-tenant",
                Roles = ["sponsor_admin"],
                ProductFamilies = [],
            };
            await familyGuard.InvokeAsync(unentitledCtx, _ => Task.CompletedTask);
            unentitledCtx.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            productFamilySurfacesVerified.Add(surface);

            var scopedCtx = new DefaultHttpContext();
            scopedCtx.Request.Method = HttpMethods.Post;
            scopedCtx.Request.Path = $"/api/v1/{surface}/items";
            scopedCtx.Request.ContentType = "application/json";
            byte[] payload = Encoding.UTF8.GetBytes("""{"country":"JP"}""");
            scopedCtx.Request.Body = new System.IO.MemoryStream(payload);
            scopedCtx.Request.ContentLength = payload.Length;
            scopedCtx.Response.Body = new System.IO.MemoryStream();
            scopedCtx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
            {
                UserId = $"holder-{surface}",
                TenantId = "scoped-surface-tenant",
                Roles = ["sponsor_admin"],
                ProductFamilies = TestSecurityContext.AllProductFamilies,
                TenantScoping = tightScoping,
            };
            await scopingGuard.InvokeAsync(scopedCtx, _ => Task.CompletedTask);
            scopedCtx.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            scopingSurfacesVerified.Add(surface);
        }

        productFamilySurfacesVerified.Count.Should().Be(
            28,
            $"all 28 product-gated /api/v1/<surface> backend surfaces must enforce ProductFamilies (verified: {string.Join(", ", productFamilySurfacesVerified.OrderBy(s => s))})");
        scopingSurfacesVerified.Count.Should().Be(
            29,
            $"all 29 /api/v1/<surface> backend surfaces must enforce SubscriptionScoping caps (verified: {string.Join(", ", scopingSurfacesVerified.OrderBy(s => s))})");
    }

    [Fact(DisplayName = "AllTwentyBackendSurfaces_RejectOversizedJsonPayloadsAbove64KiB_WithUncontractedCountryOrPhase")]
    public async Task AllTwentyBackendSurfacesRejectOversizedJsonPayloadsAbove64KiBWithUncontractedCountryOrPhase()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;
        var scoping = new TenantScopingCaps("Phase I", 12, ["US"], SiteCount: 1, ParticipantCount: 1, ActiveStudyCount: 1);
        string pad = new('x', 70_000);

        string[] oversizedPayloads =
        [
            $$"""{"pad":"{{pad}}","country_code":"DE"}""",
            $$$"""{"pad":"{{{pad}}}","nested":{"items":[{"country":"JP"}]}}""",
            $$"""{"pad":"{{pad}}","study_phase":"Phase III"}""",
        ];

        var verifiedSurfaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (host, boot) in ServiceHosts.All)
        {
            var tenantResolver = new DeterministicTenantCodeResolver();
            await using var booted = boot(services =>
            {
                CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, tenantResolver);
                services.AddSingleton<IAuthorizationMiddlewareResultHandler, ExpiryProbeResultHandler>();
            });

            using var client = booted.CreateUnsignedClient();
            var candidates = booted.Endpoints
                .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
                .ToList();

            foreach (var endpoint in candidates)
            {
                string method = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Get;
                string url = MaterializeRoute(endpoint.RoutePattern);
                string? surface = ExtractApiV1Surface(url);
                if (surface is null || verifiedSurfaces.Contains(surface))
                {
                    continue;
                }

                bool isMutating = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
                string? permission = ExtractFirstPermission(endpoint);
                bool isScopingExempt = endpoint.Metadata.GetMetadata<AllowBaselineProductFamilyMetadata>() is not null
                    || endpoint.Metadata.GetMetadata<AllowExpiredTenantWriteMetadata>() is not null
                    || string.Equals(permission, "etmf_document:export", StringComparison.Ordinal)
                    || url.StartsWith("/api/v1/kernel/entitlements", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("/api/v1/kernel/locks", StringComparison.OrdinalIgnoreCase);

                if (!isMutating || isScopingExempt)
                {
                    continue;
                }

                GatewayIdentity baseCaller = permission is not null
                    ? CallerHolding(permission)
                    : TestSecurityContext.Identity($"holder-large-{surface}", "Sponsor Admin");

                var caller = baseCaller with
                {
                    TenantId = $"scoped-large-{surface}",
                    StudyIds = ["*"],
                    SiteIds = ["SITE-101"],
                    ProductFamilies = TestSecurityContext.AllProductFamilies,
                    TenantScoping = scoping,
                    ChangeReason = "Verify >64 KiB fail-closed JSON scoping inspection",
                };

                foreach (string oversizedJson in oversizedPayloads)
                {
                    Encoding.UTF8.GetByteCount(oversizedJson).Should().BeGreaterThan(65_536);
                    using var req = new HttpRequestMessage(new HttpMethod(method), url)
                    {
                        Content = new StringContent(oversizedJson, Encoding.UTF8, "application/json"),
                    };
                    req.Headers.Add(ProbeHeader, "1");
                    foreach (var (key, value) in caller.ToSignedHeaders(now, secret))
                    {
                        req.Headers.TryAddWithoutValidation(key, value);
                    }

                    using var res = await client.SendAsync(req, ct);
                    string body = await res.Content.ReadAsStringAsync(ct);
                    res.StatusCode.Should().Be(
                        HttpStatusCode.Forbidden,
                        $"surface '{surface}' ({host} {method} {url}) must reject >64 KiB JSON scoping violation with 403. Body: {body}");
                    using var problem = JsonDocument.Parse(body);
                    problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
                }

                verifiedSurfaces.Add(surface);
            }
        }

        foreach ((string hostKey, string surface) in new[]
        {
            ("eisf", "eisf"),
            ("fileshare", "fileshare"),
            ("org", "org"),
            ("quality", "quality"),
            ("knowledge", "knowledge"),
        })
        {
            await using var booted = ServiceHosts.All[hostKey](services =>
            {
                CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, new DeterministicTenantCodeResolver());
            });

            var scopingGuard = booted.Services.GetRequiredService<SubscriptionScopingGuardMiddleware>();
            foreach (string oversizedJson in oversizedPayloads)
            {
                byte[] payload = Encoding.UTF8.GetBytes(oversizedJson);
                payload.Length.Should().BeGreaterThan(65_536);

                var scopedCtx = new DefaultHttpContext();
                scopedCtx.Request.Method = HttpMethods.Post;
                scopedCtx.Request.Path = $"/api/v1/{surface}/items";
                scopedCtx.Request.ContentType = "application/json";
                scopedCtx.Request.Body = new System.IO.MemoryStream(payload);
                scopedCtx.Request.ContentLength = payload.Length;
                scopedCtx.Response.Body = new System.IO.MemoryStream();
                scopedCtx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
                {
                    UserId = $"holder-large-{surface}",
                    TenantId = $"scoped-large-{surface}",
                    Roles = ["sponsor_admin"],
                    ProductFamilies = TestSecurityContext.AllProductFamilies,
                    TenantScoping = scoping,
                };

                bool nextRan = false;
                await scopingGuard.InvokeAsync(scopedCtx, _ =>
                {
                    nextRan = true;
                    return Task.CompletedTask;
                });

                nextRan.Should().BeFalse();
                scopedCtx.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
                scopedCtx.Response.Body.Position = 0;
                using var problem = await JsonDocument.ParseAsync(scopedCtx.Response.Body, cancellationToken: ct);
                problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
            }

            verifiedSurfaces.Add(surface);
        }

        verifiedSurfaces.Count.Should().Be(29);
    }

    [Fact(DisplayName = "EndToEndScopingHarness_EnforcesPaddedBatchCertify_UnmodifiedGreenlightCountry_SiteCap_SitelessParticipantCap_AndPreservesDicomBinary")]
    public async Task EndToEndScopingHarnessEnforcesPaddedBatchCertifyUnmodifiedGreenlightCountrySiteCapSitelessParticipantCapAndPreservesDicomBinary()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var now = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;
        var scoping = new TenantScopingCaps("Phase I", 12, ["US"], SiteCount: 1, ParticipantCount: 1, ActiveStudyCount: 1);

        // 1 & 2 & 3. CTMS verification:
        //    (a) > 65,536-byte padded JSON on POST /api/v1/ctms/startup/matrix/batch-certify with "country_code":"DE" -> 403 K.Commercial.ScopingCapExceeded
        //    (b) Modifying an existing CtmsSiteGreenlightGate whose CountryCode is "DE" (without touching CountryCode) -> 403 K.Commercial.ScopingCapExceeded
        //    (c) Distinct CTMS site_id cap (SiteCount: 1) allows multiple milestones on SITE-CAP-1 and blocks SITE-CAP-2 with 403 K.Commercial.ScopingCapExceeded
        var ctmsTenantResolver = new DeterministicTenantCodeResolver();
        string ctmsDbName = $"ctms-scoping-e2e-{Guid.NewGuid():N}";
        await using (var ctmsHost = ServiceHosts.All["ctms"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, ctmsTenantResolver);
            TestSupport.TestEfServiceProviders.ReplaceWithInMemoryDbContext<Cadence.Apps.Ctms.Infrastructure.Persistence.CtmsDbContext>(services, ctmsDbName);
            foreach (var existing in services.Where(d => d.ServiceType == typeof(ISigTokenUseStore)).ToList())
            {
                services.Remove(existing);
            }

            services.AddSingleton<ISigTokenUseStore, ProbeSigTokenUseStore>();
        }))
        {
            using var ctmsClient = ctmsHost.CreateUnsignedClient();

            // 1a. Oversized padded batch-certify JSON (> 65,536 bytes, both trailing whitespace padding and string padding) with "country_code":"DE"
            string unpaddedJson = """{"study_id":"STUDY-01","country_code":"DE","site_ids":["SITE-DE-1"],"meaning":"Inert baseline check"}""";
            string whitespacePaddedJson = unpaddedJson[..^1] + new string(' ', 66_000) + "}";
            string stringPaddedJson = $$"""{"study_id":"STUDY-01","country_code":"DE","site_ids":["SITE-DE-1"],"meaning":"{{new string('x', 70_000)}}"}""";
            Encoding.UTF8.GetByteCount(whitespacePaddedJson).Should().BeGreaterThan(65_536);
            Encoding.UTF8.GetByteCount(stringPaddedJson).Should().BeGreaterThan(65_536);

            const string batchCertifyPath = "/api/v1/ctms/startup/matrix/batch-certify";
            var certifyCaller = CallerHolding("ctms_greenlight:certify") with
            {
                TenantId = "tenant-ctms-greenlight-cap",
                StudyIds = ["STUDY-01"],
                SiteIds = ["SITE-DE-1"],
                ProductFamilies = TestSecurityContext.AllProductFamilies,
                TenantScoping = scoping,
                ChangeReason = "Attempt oversized out-of-scope batch certification",
                SigToken = TestSecurityContext.CreateSigToken(
                    userId: CallerHolding("ctms_greenlight:certify").UserId,
                    action: batchCertifyPath,
                    semanticAction: "ctms.greenlight.batch_certify",
                    issuedAt: now),
            };

            foreach (string candidatePaddedJson in new[] { whitespacePaddedJson, stringPaddedJson })
            {
                using var paddedReq = new HttpRequestMessage(HttpMethod.Post, batchCertifyPath)
                {
                    Content = new StringContent(candidatePaddedJson, Encoding.UTF8, "application/json"),
                };
                foreach (var (key, value) in certifyCaller.ToSignedHeaders(now, secret))
                {
                    paddedReq.Headers.TryAddWithoutValidation(key, value);
                }

                using var paddedRes = await ctmsClient.SendAsync(paddedReq, ct);
                string paddedBody = await paddedRes.Content.ReadAsStringAsync(ct);
                paddedRes.StatusCode.Should().Be(HttpStatusCode.Forbidden, paddedBody);
                using var problem = JsonDocument.Parse(paddedBody);
                problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
            }

            // 1b. Seed a pre-existing CtmsSiteGreenlightGate with CountryCode = "DE" under system scope, then certify it
            //     via POST /api/v1/ctms/startup/sites/SITE-DE-1/greenlight/certify?study_id=STUDY-01 (CountryCode unmodified on Modified entity).
            Guid greenlightTenantGuid = DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-ctms-greenlight-cap");
            await using (var seedScope = ctmsHost.Services.CreateAsyncScope())
            {
                var tenantScope = seedScope.ServiceProvider.GetRequiredService<ITenantScope>();
                using var bound = tenantScope.Bind(greenlightTenantGuid);
                var db = seedScope.ServiceProvider.GetRequiredService<Cadence.Apps.Ctms.Infrastructure.Persistence.CtmsDbContext>();
                db.CtmsSiteGreenlightGates.Add(new Cadence.Apps.Ctms.Domain.CtmsSiteGreenlightGate("gate-de-1")
                {
                    StudyId = "STUDY-01",
                    SiteId = "SITE-DE-1",
                    SiteName = "Charite Berlin",
                    CountryCode = "DE",
                    ReadinessPercentage = 100,
                    FacetRegulatoryIrb = true,
                    FacetCtaBudget = true,
                    FacetEisfBaseline = true,
                    FacetDoaLog = true,
                    FacetStaffTraining = true,
                    FacetIpRelease = true,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "seed",
                    ReasonForChange = "Pre-existing gate prior to scoped subscription",
                });
                await db.SaveChangesAsync(ct);
            }

            const string singleCertifyAction = "/api/v1/ctms/startup/sites/SITE-DE-1/greenlight/certify";
            var singleCertifyCaller = certifyCaller with
            {
                ChangeReason = "Certify pre-existing DE greenlight gate without modifying CountryCode",
                SigToken = TestSecurityContext.CreateSigToken(
                    userId: certifyCaller.UserId,
                    action: singleCertifyAction,
                    semanticAction: "ctms.greenlight.certify",
                    issuedAt: now),
            };

            using (var modReq = new HttpRequestMessage(HttpMethod.Post, $"{singleCertifyAction}?study_id=STUDY-01"))
            {
                foreach (var (key, value) in singleCertifyCaller.ToSignedHeaders(now, secret))
                {
                    modReq.Headers.TryAddWithoutValidation(key, value);
                }

                using var modRes = await ctmsClient.SendAsync(modReq, ct);
                string modBody = await modRes.Content.ReadAsStringAsync(ct);
                modRes.StatusCode.Should().Be(HttpStatusCode.Forbidden, modBody);
                using var problem = JsonDocument.Parse(modBody);
                problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
            }

            // 2. Distinct CTMS site cap (SiteCount: 1) on a clean tenant
            var milestoneCaller = CallerHolding("ctms_site_milestone:create") with
            {
                TenantId = "tenant-ctms-site-cap",
                StudyIds = ["STUDY-01"],
                SiteIds = ["SITE-CAP-1"],
                ProductFamilies = TestSecurityContext.AllProductFamilies,
                TenantScoping = scoping,
                ChangeReason = "Create site milestone under SiteCount=1",
            };

            async Task<HttpResponseMessage> PostSiteMilestoneAsync(string siteId, string milestoneType)
            {
                var perSiteCaller = milestoneCaller with { SiteIds = [siteId] };
                var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ctms/site-milestones")
                {
                    Content = new StringContent(
                        $$"""{"site_id":"{{siteId}}","study_id":"STUDY-01","milestone_type":"{{milestoneType}}","status":"PLANNED","reason_for_change":"Create site milestone under SiteCount=1"}""",
                        Encoding.UTF8,
                        "application/json"),
                };
                foreach (var (key, value) in perSiteCaller.ToSignedHeaders(now, secret))
                {
                    req.Headers.TryAddWithoutValidation(key, value);
                }

                return await ctmsClient.SendAsync(req, ct);
            }

            using (var site1First = await PostSiteMilestoneAsync("SITE-CAP-1", "IRB_APPROVAL"))
            {
                site1First.StatusCode.Should().Be(HttpStatusCode.Created, await site1First.Content.ReadAsStringAsync(ct));
            }

            using (var site1Second = await PostSiteMilestoneAsync("SITE-CAP-1", "SITE_INITIATED"))
            {
                site1Second.StatusCode.Should().Be(HttpStatusCode.Created, await site1Second.Content.ReadAsStringAsync(ct));
            }

            using (var site2Blocked = await PostSiteMilestoneAsync("SITE-CAP-2", "IRB_APPROVAL"))
            {
                string site2Body = await site2Blocked.Content.ReadAsStringAsync(ct);
                site2Blocked.StatusCode.Should().Be(HttpStatusCode.Forbidden, site2Body);
                using var problem = JsonDocument.Parse(site2Body);
                problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
            }

            // CtmsDoaTaskEndorsement (KernelSiteCode + TenantId value objects) also enforces distinct SiteCount=1.
            Guid siteCapTenantGuid = DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-ctms-site-cap");
            await using (var doaScope = ctmsHost.Services.CreateAsyncScope())
            {
                var tenantScope = doaScope.ServiceProvider.GetRequiredService<ITenantScope>();
                using var bound = tenantScope.Bind(siteCapTenantGuid);
                using var boundScoping = tenantScope.BindScoping(scoping);
                var db = doaScope.ServiceProvider.GetRequiredService<Cadence.Apps.Ctms.Infrastructure.Persistence.CtmsDbContext>();

                db.CtmsDoaTaskEndorsements.Add(new Cadence.Apps.Ctms.Domain.CtmsDoaTaskEndorsement("doa-cap-same")
                {
                    StudyId = "STUDY-01",
                    SiteId = "SITE-CAP-1",
                    StaffUserId = "staff-01",
                    TaskCodes = "[\"EC_INFORMED_CONSENT\"]",
                    StartDate = "2026-01-15",
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "svc:scoping-unit-test",
                    ReasonForChange = "Admit DOA endorsement on contracted site",
                });
                await db.SaveChangesAsync(ct);

                db.CtmsDoaTaskEndorsements.Add(new Cadence.Apps.Ctms.Domain.CtmsDoaTaskEndorsement("doa-cap-exceeded")
                {
                    StudyId = "STUDY-01",
                    SiteId = "SITE-CAP-3",
                    StaffUserId = "staff-02",
                    TaskCodes = "[\"EC_INFORMED_CONSENT\"]",
                    StartDate = "2026-01-15",
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "svc:scoping-unit-test",
                    ReasonForChange = "Attempt DOA endorsement on uncontracted site count",
                });
                Func<Task> saveOverCapDoa = () => db.SaveChangesAsync(ct);
                (await saveOverCapDoa.Should().ThrowAsync<InvalidOperationException>())
                    .Which.Message.Should().StartWith("K.Commercial.ScopingCapExceeded:");
            }
        }

        // 3. Siteless participant cap (ParticipantCount: 1) on BeaconDbContext (Platform.Host)
        var beaconTenantResolver = new DeterministicTenantCodeResolver();
        string beaconDbName = $"beacon-scoping-e2e-{Guid.NewGuid():N}";
        await using (var platformHost = ServiceHosts.All["platform-host"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, beaconTenantResolver);
            TestSupport.TestEfServiceProviders.ReplaceWithInMemoryDbContext<Cadence.Products.Beacon.Persistence.BeaconDbContext>(services, beaconDbName);
            services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>());
        }))
        {
            var authorityStore = platformHost.Services.GetRequiredService<IGxPAuthorityStore>();
            Guid participantCapTenantGuid = DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-exec-participant-cap");
            authorityStore.Grant(
                new Cadence.Core.GxP.Identity.ClinicalTenantId(participantCapTenantGuid),
                "inv-cap-01",
                "beacon.subjects.write");

            using var beaconClient = platformHost.CreateUnsignedClient();
            var subjectCaller = TestSecurityContext.Identity("inv-cap-01", "investigator") with
            {
                TenantId = "tenant-exec-participant-cap",
                StudyIds = ["STUDY-01"],
                SiteIds = ["SITE-CAP-1"],
                ProductFamilies = TestSecurityContext.AllProductFamilies,
                TenantScoping = scoping,
                ChangeReason = "Enroll siteless decentralized participant",
            };

            async Task<HttpResponseMessage> PostSitelessSubjectAsync(string subjectCode)
            {
                var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects")
                {
                    Content = new StringContent(
                        $$"""{"subject_code":"{{subjectCode}}","study_key":"STUDY-01","site_key":null,"demographics":null}""",
                        Encoding.UTF8,
                        "application/json"),
                };
                foreach (var (key, value) in subjectCaller.ToSignedHeaders(now, secret))
                {
                    req.Headers.TryAddWithoutValidation(key, value);
                }

                return await beaconClient.SendAsync(req, ct);
            }

            using (var subj1 = await PostSitelessSubjectAsync("SUBJ-CAP-001"))
            {
                subj1.StatusCode.Should().Be(HttpStatusCode.Created, await subj1.Content.ReadAsStringAsync(ct));
            }

            using var subj2 = await PostSitelessSubjectAsync("SUBJ-CAP-002");
            string subj2Body = await subj2.Content.ReadAsStringAsync(ct);
            subj2.StatusCode.Should().Be(HttpStatusCode.Forbidden, subj2Body);
            using var subj2Problem = JsonDocument.Parse(subj2Body);
            subj2Problem.RootElement.GetProperty("code").GetString().Should().Be("K.Commercial.ScopingCapExceeded");
        }

        // 4. Non-JSON DICOM binary stream (> 65,536 bytes) on /api/v1/imaging/studies is NOT inspected or blocked by SubscriptionScopingGuardMiddleware
        await using var imagingHost = ServiceHosts.All["imaging"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, new DeterministicTenantCodeResolver());
            services.AddSingleton<IAuthorizationMiddlewareResultHandler, ExpiryProbeResultHandler>();
        });

        using var imagingClient = imagingHost.CreateUnsignedClient();
        var imagingCaller = CallerHolding("imaging_study:upload") with
        {
            TenantId = "tenant-imaging-dicom",
            StudyIds = ["STUDY-01"],
            SiteIds = ["SITE-CAP-1"],
            ProductFamilies = TestSecurityContext.AllProductFamilies,
            TenantScoping = scoping,
            ChangeReason = "Upload binary DICOM instance",
        };

        byte[] dicomBytes = new byte[80_000];
        Encoding.ASCII.GetBytes("""{"country_code":"DE"}""").CopyTo(dicomBytes, 128);
        var dicomContent = new ByteArrayContent(dicomBytes);
        dicomContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/dicom");

        using var dicomReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/imaging/studies?studyId=STUDY-01&siteId=SITE-CAP-1&subjectId=SUBJ-CAP-001")
        {
            Content = dicomContent,
        };
        dicomReq.Headers.Add(ProbeHeader, "1");
        foreach (var (key, value) in imagingCaller.ToSignedHeaders(now, secret))
        {
            dicomReq.Headers.TryAddWithoutValidation(key, value);
        }

        using var dicomRes = await imagingClient.SendAsync(dicomReq, ct);
        dicomRes.StatusCode.Should().Be(HttpStatusCode.NoContent, "non-JSON application/dicom streams must pass through SubscriptionScopingGuardMiddleware untouched");
    }

    private static string? ExtractApiV1Surface(string path)
    {
        const string prefix = "/api/v1/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || path.Length <= prefix.Length)
        {
            return null;
        }

        string remainder = path[prefix.Length..];
        int slashIndex = remainder.IndexOf('/');
        string segment = slashIndex >= 0 ? remainder[..slashIndex] : remainder;
        return string.Equals(segment, "status", StringComparison.OrdinalIgnoreCase)
            || string.Equals(segment, "signatures", StringComparison.OrdinalIgnoreCase)
            ? null
            : segment.ToLowerInvariant();
    }

    private static string? ExtractFirstPermission(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => a.Policy)
            .Where(p => p is not null && p.StartsWith(PermissionPolicyProvider.PolicyPrefix, StringComparison.Ordinal))
            .Select(p => p![PermissionPolicyProvider.PolicyPrefix.Length..])
            .FirstOrDefault();

    private static GatewayIdentity CallerHolding(string permission)
    {
        string role = PermissionMatrix.ROLE_PERMISSIONS.Keys
            .Order(StringComparer.Ordinal)
            .First(candidate => !string.Equals(candidate, "auditor", StringComparison.Ordinal) && Holds(candidate, permission));
        return TestSecurityContext.Identity($"holder-{permission}", role);
    }

    private static bool Holds(string role, string permission) =>
        PermissionMatrix.HasPermission(
            new Principal { Roles = RoleNormalization.GetNormalizedRoles([role]), RawRoles = [role] },
            permission);

    private static string MaterializeRoute(RoutePattern pattern)
    {
        var segments = pattern.PathSegments.Select(segment =>
            string.Concat(segment.Parts.Select(part => part switch
            {
                RoutePatternLiteralPart literal => literal.Content,
                RoutePatternSeparatorPart separator => separator.Content,
                RoutePatternParameterPart param => SampleParameterValue(param),
                _ => "sample",
            })));
        return "/" + string.Join("/", segments);
    }

    private static string SampleParameterValue(RoutePatternParameterPart param)
    {
        bool isGuid = param.ParameterPolicies.Any(p => string.Equals(p.Content, "guid", StringComparison.OrdinalIgnoreCase));
        if (isGuid)
        {
            return "01960000-0000-7000-8000-000000000101";
        }

        bool isInt = param.ParameterPolicies.Any(p =>
            string.Equals(p.Content, "int", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Content, "long", StringComparison.OrdinalIgnoreCase));
        return isInt ? "1" : "SITE-101";
    }

    private sealed class ProbeSigTokenUseStore : ReplayCache, IDurableSigTokenUseStore;

    private sealed class CountingSigTokenUseStore : IDurableSigTokenUseStore
    {
        private readonly ReplayCache _inner = new();

        public int ConsumeCalls { get; private set; }

        public Task<bool> TryRecordFirstUseAsync(string tokenId, DateTimeOffset retainUntil, System.Threading.CancellationToken cancellationToken)
        {
            ConsumeCalls++;
            return _inner.TryRecordFirstUseAsync(tokenId, retainUntil, cancellationToken);
        }

        public Task<bool> TryRecordFirstUseBatchAsync(
            System.Collections.Generic.IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
            System.Threading.CancellationToken cancellationToken)
        {
            ConsumeCalls += uses.Count;
            return _inner.TryRecordFirstUseBatchAsync(uses, cancellationToken);
        }
    }

    private sealed class ExpiryProbeResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _inner = new();

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Succeeded
                && context.Request.Headers.ContainsKey(ProbeHeader)
                && context.GetEndpoint() is { } matchedEndpoint)
            {
                context.SetEndpoint(new Endpoint(
                    ctx =>
                    {
                        ctx.Response.Headers[ProbeHeader] = "admitted";
                        ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                        return Task.CompletedTask;
                    },
                    matchedEndpoint.Metadata,
                    matchedEndpoint.DisplayName));
            }

            await _inner.HandleAsync(next, context, policy, authorizeResult);
        }
    }

    private sealed class UnlockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public System.Threading.Tasks.Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            System.Threading.CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult(true);
    }
}
