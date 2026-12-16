using System;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Core.GxP.Signatures;
using Cadence.Database;
using Cadence.Database.Signatures;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Security;

public static partial class GxPProductSignatures
{
    /// <summary>
    /// Registers the single Core-owned durable signature token store (<see cref="CoreSignatureTokenDbContext"/>)
    /// for <c>Cadence.Platform.Host</c>, replacing any process-local replay cache so every product module shares
    /// one global replay-prevention domain regardless of module registration order.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration providing the PostgreSQL connection string.</param>
    public static IServiceCollection AddCoreGxPDurableSignatureTokens(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.RegisterCadencePostgresDbContext<CoreSignatureTokenDbContext>(
            configuration,
            environment: null,
            schema: CoreSignatureTokenDbContext.CoreSchemaName,
            configureOptions: static (_, options) =>
                options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning)));

        services.RemoveAll<IGxPSignatureReceiptStore>();
        services.AddSingleton<IGxPSignatureReceiptStore, PostgresGxPSignatureReceiptStore>();
        services.TryAddSingleton<ISigTokenRetentionGuard, CoreSignatureReceiptRetentionGuard>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRecoverySchemaParticipant, CoreSignatureRecoveryParticipant>());
        return services.AddCadenceDurableSigTokenStore<CoreSignatureTokenDbContext>();
    }
}
