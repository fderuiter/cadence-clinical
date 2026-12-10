using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Cadence.Core.GxP.Signatures;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Products.Assure.Quality;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Blueprint.Endpoints;
using Cadence.Products.Folio.ESource;
using Cadence.Products.Lens.Endpoints;
using Cadence.Products.Vigil.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Endpoint metadata governance tests asserting that every product service invoking
/// <see cref="IGxPESignatureService.Sign"/> is backed by <c>ElectronicSignatureRequired</c>-gated routes on
/// <c>Cadence.Platform.Host</c>, including all Atlas and Beacon regulated signing routes.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProductSigningEndpointGovernanceTests
{
    /// <summary>
    /// Exhaustive map from every concrete product service referencing <see cref="IGxPESignatureService"/> to the
    /// HTTP route patterns on <c>Cadence.Platform.Host</c> that must carry <see cref="ElectronicSignatureRequired"/>.
    /// Adding a new product service that injects <see cref="IGxPESignatureService"/> requires registering its signed
    /// route(s) here so no regulated signing endpoint can silently bypass step-up <c>X-Sig-Token</c> enforcement.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string[]> GovernedSigningServiceRoutes =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Cadence.Products.Allocate.Unblinding.AllocateUnblindingService"] =
            [
                "POST /api/v1/allocate/unblinding/emergency",
            ],
            ["Cadence.Products.Assure.Disposition.AssureReleaseDispositionService"] =
            [
                "POST /api/v1/assure/release-dispositions",
            ],
            ["Cadence.Products.Assure.Quality.AssureInspectionBinderService"] =
            [
                "POST /api/v1/assure/inspection-binder",
            ],
            ["Cadence.Products.Assure.Quality.AssureLockGovernanceService"] =
            [
                "POST /api/v1/assure/lock",
            ],
            ["Cadence.Products.Atlas.Delegation.AtlasDelegationService"] =
            [
                "POST /api/v1/atlas/delegation/grant",
                "POST /api/v1/atlas/delegation/revoke",
            ],
            ["Cadence.Products.Beacon.Consent.BeaconConsentService"] =
            [
                "POST /api/v1/participant/studies/{studyKey:guid}/consent",
                "POST /api/v1/participant/studies/{studyKey:guid}/consent/withdraw",
            ],
            ["Cadence.Products.Folio.ESource.FolioESourceService"] =
            [
                "POST /api/v1/folio/esource",
            ],
        };

    /// <summary>
    /// Read-only verification services that inject <see cref="IGxPESignatureService"/> exclusively to call
    /// <c>Verify</c> / <c>VerifyPersistedAsync</c> (never <c>Sign</c>).
    /// </summary>
    private static readonly string[] ReadOnlyVerificationServices =
    [
        "Cadence.Products.Assure.Quality.AssureInspectionBinderVerifier",
    ];

    /// <summary>
    /// Additional regulated product signing routes that enforce <see cref="ElectronicSignatureRequired"/> directly
    /// (e.g. staff consent recording, amendment re-consent, site greenlight certification).
    /// </summary>
    private static readonly string[] AdditionalRegulatedProductRoutes =
    [
        "POST /api/v1/atlas/startup/greenlight/certify",
        "POST /api/v1/beacon/subjects/{subjectId}/consent",
        "POST /api/v1/beacon/subjects/{subjectId}/consents",
        "POST /api/v1/beacon/amendments/reconsent",
    ];

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public void EveryProductServiceInvokingGxPESignatureService_HasElectronicSignatureRequiredEndpointMetadata()
    {
        Assembly[] productAssemblies =
        [
            typeof(AllocateUnblindingService).Assembly,
            typeof(AssureInspectionBinderService).Assembly,
            typeof(AtlasDelegationService).Assembly,
            typeof(BeaconConsentService).Assembly,
            typeof(BlueprintEndpoints).Assembly,
            typeof(FolioESourceService).Assembly,
            typeof(LensEndpoints).Assembly,
            typeof(VigilEndpoints).Assembly,
        ];

        string[] discoveredSigningServices = productAssemblies
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => type is { IsClass: true, IsAbstract: false })
            .Where(DependsOnGxPESignatureService)
            .Select(static type => type.FullName!)
            .Except(ReadOnlyVerificationServices, StringComparer.Ordinal)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();

        discoveredSigningServices.Should().BeEquivalentTo(
            GovernedSigningServiceRoutes.Keys,
            "every product service invoking IGxPESignatureService.Sign must be mapped in GovernedSigningServiceRoutes with verified ElectronicSignatureRequired route metadata");

        using var host = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
            .UseTestPostgresConnectionString()
            .ConfigureTestServices(services => services.RemoveBackgroundHostedServices()));

        EndpointDataSource endpointSource = host.Services.GetRequiredService<EndpointDataSource>();
        var participantAppBuilder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        using var participantApp = participantAppBuilder.Build();
        Cadence.Products.Beacon.Endpoints.BeaconEndpoints.MapBeaconParticipantEndpoints(participantApp);
        IEnumerable<Endpoint> participantEndpoints = ((IEndpointRouteBuilder)participantApp)
            .DataSources
            .SelectMany(static ds => ds.Endpoints);

        Dictionary<string, RouteEndpoint> routesByKey = endpointSource.Endpoints
            .Concat(participantEndpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(static endpoint =>
            {
                IEnumerable<string> methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                    ?? [HttpMethods.Post];
                string pattern = "/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/');
                return methods.Select(method => (Key: $"{method.ToUpperInvariant()} {pattern}", Endpoint: endpoint));
            })
            .GroupBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First().Endpoint, StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> allRequiredRoutes = GovernedSigningServiceRoutes.Values
            .SelectMany(static routes => routes)
            .Concat(AdditionalRegulatedProductRoutes);

        foreach (string requiredRoute in allRequiredRoutes)
        {
            routesByKey.Should().ContainKey(
                requiredRoute,
                $"regulated product signing route '{requiredRoute}' must be mapped on Cadence.Platform.Host");

            RouteEndpoint endpoint = routesByKey[requiredRoute];
            endpoint.Metadata.GetMetadata<ElectronicSignatureRequired>().Should().NotBeNull(
                $"regulated product signing route '{requiredRoute}' must carry ElectronicSignatureRequired metadata");
        }
    }

    private static bool DependsOnGxPESignatureService(Type type)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        bool ctorParam = type.GetConstructors(Flags)
            .SelectMany(static ctor => ctor.GetParameters())
            .Any(static p => p.ParameterType == typeof(IGxPESignatureService));
        bool field = type.GetFields(Flags)
            .Any(static f => f.FieldType == typeof(IGxPESignatureService));
        return ctorParam || field;
    }
}
