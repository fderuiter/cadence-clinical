using System;

using Cadence.Modules.Intelligence.Evaluation.Production;
using Cadence.Modules.Intelligence.Evaluation.Runs;
using Cadence.Modules.Intelligence.Evaluation.Sets;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Modules.Intelligence.Evaluation;

/// <summary>Registers the evaluation harness and, once its ports exist, the production signal recorder (ADR-2634).</summary>
public static class IntelligenceEvaluationServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="EvaluationHarness"/> and server-side evaluation (ADR-2634 §4.4): the shipped evaluation set
    /// catalog (<see cref="EmbeddedEvaluationSetCatalog"/>), the process's <see cref="ServerEvaluationSeal"/>, the
    /// <see cref="ServerEvaluationOptions"/> read from the host's configuration, and <see cref="ServerEvaluationRunner"/>.
    /// <c>IClock</c> comes from the host; the runner's other ports from the module.
    /// </summary>
    public static IServiceCollection AddIntelligenceEvaluation(this IServiceCollection services)
    {
        services.TryAddSingleton<EvaluationHarness>();
        services.TryAddSingleton<ServerEvaluationSeal>();
        services.TryAddSingleton<IEvaluationSetCatalog>(sp => new EmbeddedEvaluationSetCatalog(sp.GetServices<EvaluationSetSource>()));
        services.TryAddSingleton(sp => ServerEvaluationOptions.From(sp.GetService<IConfiguration>()));
        services.TryAddScoped<ServerEvaluationRunner>();
        return services;
    }

    /// <summary>
    /// Adds an evaluation set the server can run configurations against, besides the sets embedded in the module
    /// (<c>*.evalset.json</c> resources). The catalog still verifies it against the hash a configuration pins.
    /// </summary>
    public static IServiceCollection AddEvaluationSetSource(this IServiceCollection services, string name, string json)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        services.AddSingleton(new EvaluationSetSource(name, json));
        return services;
    }

    /// <summary>
    /// Adds <see cref="ProductionSignalRecorder"/> with its ports: where outcomes are stored and where Quality signals go.
    /// The module registers how a configuration is suspended (<c>ITaskConfigurationSuspension</c>, ADR-2631). The outcome
    /// store and the Quality module call this when they provide theirs; until then the recorder is not registered, so the
    /// host's container stays valid.
    /// </summary>
    public static IServiceCollection AddProductionSignals<TStore, TSink>(this IServiceCollection services)
        where TStore : class, IProposalOutcomeStore
        where TSink : class, IQualitySignalSink
    {
        services.TryAddScoped<IProposalOutcomeStore, TStore>();
        services.TryAddScoped<IQualitySignalSink, TSink>();
        services.TryAddScoped<ProductionSignalRecorder>();
        return services;
    }
}
