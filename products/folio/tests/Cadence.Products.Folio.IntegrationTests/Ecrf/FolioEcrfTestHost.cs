using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Ddf;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Activity;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Application.Search;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Search;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Folio.Ecrf;
using Cadence.Rules;
using Cadence.Security.Audit;
using Cadence.Security.Authentication;
using Cadence.Security.DataProtection;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;
using Cadence.Standards;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Lean in-memory ASP.NET Core <see cref="TestServer"/> host wiring the Clinical Kernel API
/// and Cadence Folio eCRF module directly against PostgreSQL without referencing
/// <c>apps/kernel-api/src/Cadence.Kernel.Host.csproj</c>.
/// </summary>
public sealed class FolioEcrfTestHost : IAsyncDisposable, IDisposable
{
    private static readonly string[] PlatformOperators =
    [
        KernelAuthorityOptions.ExecutionQueryProjectionOperator.Id,
    ];

    private readonly WebApplication _app;
    private bool _disposed;

    private FolioEcrfTestHost(WebApplication app)
    {
        _app = app;
        Server = app.GetTestServer();
    }

    /// <summary>Root service provider of the started test host.</summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>Underlying ASP.NET Core <see cref="TestServer"/>.</summary>
    public TestServer Server { get; }

    /// <summary>
    /// Starts an in-process Kernel + Folio eCRF HTTP host backed by <paramref name="connectionString"/>.
    /// </summary>
    public static FolioEcrfTestHost Start(
        string? connectionString,
        Action<IServiceCollection>? configureServices = null,
        Action<ILoggingBuilder>? configureLogging = null,
        string environmentName = "Development")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        TestHostFactoryTimeout.EnsureDefaultTimeout();

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName,
        });

        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:cadence"] = connectionString,
            ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            [AuditSecretKey.EnvironmentVariable] = TestSecurityContext.AuditLogSecretKey,
            [CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey] = "true",
            [BiometricLivenessOptions.ConfigurationKey] = TestSecurityContext.BiometricLivenessKeyBase64,
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddCadenceSecurity();
        builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
        });

        builder.Services.AddCadencePostgresOptions(builder.Configuration, builder.Environment);
        builder.Services.AddKernelLockCertificateSigner(builder.Configuration);
        builder.Services.AddAuditCheckpointSigning(builder.Configuration);
        builder.Services.AddProtectedExportSigning(builder.Configuration);
        builder.Services.AddSingleton<IClock>(SystemClock.Instance);
        builder.Services.AddHttpContextAccessor();

        builder.Services
            .AddKernelPersistence(connectionString)
            .AddKernelScopeGraph()
            .AddKernelNavigation()
            .AddKernelSearchStore()
            .AddKernelSearch()
            .AddKernelAuthorization()
            .AddKernelAuthorityEvaluator(PlatformOperators)
            .AddKernelActivityProjection()
            .AddKernelActivityStream()
            .AddKernelSimulationInputs()
            .AddKernelSimulation()
            .AddKernelStandardsPersistence()
            .AddKernelStandards()
            .AddKernelValidationPersistence()
            .AddKernelValidation()
            .AddKernelWorkQueues()
            .AddCadenceRules()
            .AddCadenceCollectionValidation()
            .AddCadenceStandards()
            .AddKernelCommandPipeline()
            .AddKernelInProcessEvents()
            .AddKernelBackgroundJobs();

        builder.Services.AddScoped<ServiceActorScope>();
        builder.Services.AddScoped<ICurrentActor, ClaimsActorAdapter>();
        builder.Services.AddSingleton<IKernelChangeReason, SignedReasonAdapter>();
        builder.Services.AddScoped<IKernelReadAccess, KernelReadAccess>();
        builder.Services.AddSingleton<IProtocolDesignImporter, ProtocolDesignImporterService>();
        builder.Services.AddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>();
        builder.Services.AddKernelGrantVisibility();
        builder.Services.AddCadenceBiometricLiveness();
        builder.Services.AddCadenceFolioEcrfModule(connectionString);
        builder.Services.AddSingleton<IKernelTenantResolver, DirectoryTenantAdapter>();

        configureLogging?.Invoke(builder.Logging);
        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();
        app.UseExceptionHandler();
        app.UseCadenceSecurity();
        app.MapKernelApi()
            .MapKernelReads()
            .MapKernelTrust()
            .MapKernelStudyImports()
            .MapKernelProtocolGovernance()
            .MapKernelObservations()
            .MapKernelExecution()
            .MapKernelLocks()
            .MapKernelProposals()
            .MapKernelValidation()
            .MapKernelWorkQueues();
        app.MapFolioEcrfModule();

        app.StartAsync().GetAwaiter().GetResult();
        return new FolioEcrfTestHost(app);
    }

    /// <summary>
    /// Creates an <see cref="HttpClient"/> signed with gateway HMAC headers for <paramref name="identity"/>.
    /// </summary>
    public HttpClient CreateSignedClient(GatewayIdentity? identity = null)
    {
        var signingHandler = new TestSecurityContext.GatewaySigningHandler(identity ?? TestSecurityContext.DefaultIdentity)
        {
            InnerHandler = Server.CreateHandler(),
        };

        return new HttpClient(signingHandler, disposeHandler: true)
        {
            BaseAddress = Server.BaseAddress,
        };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            await _app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private sealed class SignedReasonAdapter : IKernelChangeReason
    {
        public string? Read(HttpContext context) =>
            context.Items[GatewayAuthenticationHandler.PrincipalItemKey] is Principal { ChangeReason: { Length: > 0 } reason }
                ? reason
                : null;
    }

    private sealed class DirectoryTenantAdapter(ITenantDirectory directory) : IKernelTenantResolver
    {
        public async ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken)
        {
            if (caller.FindFirst(CadenceClaimTypes.TenantId)?.Value is not { Length: > 0 } code)
            {
                return KernelTenantResolution.Unknown("Your sign-in names no tenant.");
            }

            return await directory.FindActiveByCodeAsync(code, cancellationToken).ConfigureAwait(false) is { } tenant
                ? KernelTenantResolution.Resolved(tenant)
                : KernelTenantResolution.Unknown("Your sign-in's tenant is not an active kernel tenant.");
        }
    }

    private sealed class ClaimsActorAdapter(
        IHttpContextAccessor accessor,
        ServiceActorScope service,
        ModuleServiceActor? moduleService = null) : ICurrentActor
    {
        public Actor? Actor => service.Actor ?? moduleService?.Actor ?? RequestActor;

        private Actor? RequestActor
        {
            get
            {
                if (accessor.HttpContext?.User is not { Identity.IsAuthenticated: true } user
                    || user.FindFirst(CadenceClaimTypes.Subject)?.Value is not { Length: > 0 } subject)
                {
                    return null;
                }

                try
                {
                    return Cadence.Kernel.Commands.Actor.Person(subject);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }
        }
    }
}
