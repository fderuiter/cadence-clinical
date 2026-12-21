using System.Collections.Generic;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Application.Search;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Search;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.DependencyInjection;
using Cadence.Storage;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Core kernel persistence, signing, navigation, search, and authority evaluator host slice.</summary>
internal sealed class KernelCoreHostSlice : IKernelHostSlice, IKernelPlatformOperatorContributor
{
    public int Order => 10;

    public IEnumerable<string> GetPlatformOperators(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        foreach (var devOperator in DevelopmentTenantBootstrap.Register(services, configuration, environment))
        {
            yield return devOperator;
        }

        yield return KernelAuthorityOptions.CommercialBillingOperator.Id;
        yield return KernelAuthorityOptions.KnowledgeTrainingOperator.Id;
        yield return KernelAuthorityOptions.ExecutionQueryProjectionOperator.Id;
    }

    public void ConfigureServices(KernelHostContext context)
    {
        var services = context.Services;
        services.AddOptions<CommercialQuoteOptions>()
            .Configure<IConfiguration>((quoteOptions, configuration) =>
                quoteOptions.SigningSecret ??= configuration["CommercialQuote:SigningSecret"]
                    ?? configuration["Security:GatewaySecret"]
                    ?? configuration["GATEWAY_SECRET"])
            .Validate(
                quoteOptions => !string.IsNullOrWhiteSpace(quoteOptions.SigningSecret)
                    && quoteOptions.SigningSecret.Trim().Length >= SubscriptionQuoteToken.MinSecretLength,
                $"CommercialQuote:SigningSecret must be set to a secret of at least {SubscriptionQuoteToken.MinSecretLength} characters (or unset when Security:GatewaySecret or GATEWAY_SECRET supplies one).")
            .ValidateOnStart();

        services.AddKernelLockCertificateSigner(context.Configuration);
        services.AddAuditCheckpointSigning(context.Configuration);
        services.AddProtectedExportSigning(context.Configuration);
        services.AddSingleton<InMemoryScopeLockEventSink>();
        services.AddSingleton<IScopeLockEventSink>(sp => sp.GetRequiredService<InMemoryScopeLockEventSink>());
        services.AddSingleton<IClock>(SystemClock.Instance);
        services.AddHttpContextAccessor();

        services
            .AddKernelPersistence(context.ConnectionString)
            .AddKernelScopeGraph()
            .AddKernelNavigation()
            .AddKernelSearchStore()
            .AddKernelSearch()
            .AddKernelAuthorization()
            .AddKernelAuthorityEvaluator([.. context.PlatformOperators]);
        services.AddAuditCheckpointCustody(context.Configuration, context.Environment);
    }
}
