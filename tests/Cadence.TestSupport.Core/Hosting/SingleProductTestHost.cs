using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;
using Cadence.Security.Audit;
using Cadence.Security.Authentication;
using Cadence.Security.DataProtection;
using Cadence.Security.DependencyInjection;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cadence.TestSupport.Hosting;

/// <summary>
/// Fluent builder for <see cref="SingleProductTestHost"/> so single-product endpoint tests wire only their own
/// <see cref="ICadenceProductModule"/> (plus test gateway auth, deterministic clock, and Core GxP defaults) without
/// referencing <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class SingleProductTestHostBuilder
{
    private static readonly DateTimeOffset DefaultClockTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, string?> _settings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
        ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
        [AuditSecretKey.EnvironmentVariable] = TestSecurityContext.AuditLogSecretKey,
        [CadenceDataProtectionOptions.UseEphemeralKeysConfigurationKey] = "true",
    };

    private readonly List<Action<IServiceCollection, IConfiguration>> _moduleRegistrations = [];
    private readonly List<Action<IServiceCollection, IConfiguration>> _serviceConfigurators = [];
    private readonly List<Action<WebApplication>> _appConfigurators = [];
    private readonly List<Action<IEndpointRouteBuilder>> _endpointConfigurators = [];
    private readonly List<Type> _preservedHostedServices = [];

    /// <summary>Host environment name (defaults to <c>Development</c>).</summary>
    public string EnvironmentName { get; set; } = "Development";

    /// <summary>Deterministic <see cref="IClock"/> registered in the host container.</summary>
    public IClock Clock { get; set; } = new FakeClock(DefaultClockTime);

    /// <summary>Deterministic <see cref="IGxPClock"/> registered in the host container.</summary>
    public IGxPClock GxPClock { get; set; } = new FakeGxPClock(DefaultClockTime);

    /// <summary>When <see langword="true"/> (default), strips background <c>IHostedService</c> instances for fast unit runs.</summary>
    public bool RemoveBackgroundHostedServices { get; set; } = true;

    /// <summary>When <see langword="true"/>, registers MassTransit with an in-memory transport for registered modules.</summary>
    public bool EnableMassTransit { get; set; }

    /// <summary>When <see langword="true"/> (default), silences verbose EF Core and MassTransit logs in test output.</summary>
    public bool SuppressNoisyFrameworkLogs { get; set; } = true;

    /// <summary>Sets a single configuration value before services are registered.</summary>
    public SingleProductTestHostBuilder UseSetting(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _settings[key] = value;
        return this;
    }

    /// <summary>Merges a batch of configuration values before services are registered.</summary>
    public SingleProductTestHostBuilder UseConfiguration(IEnumerable<KeyValuePair<string, string?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (KeyValuePair<string, string?> entry in values)
        {
            _settings[entry.Key] = entry.Value;
        }

        return this;
    }

    /// <summary>Sets <c>ConnectionStrings:cadence</c> for the test host.</summary>
    public SingleProductTestHostBuilder UseConnectionString(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return UseSetting("ConnectionStrings:cadence", connectionString);
    }

    /// <summary>Registers a single <see cref="ICadenceProductModule"/> by type.</summary>
    public SingleProductTestHostBuilder AddModule<TModule>()
        where TModule : class, ICadenceProductModule, new()
    {
        _moduleRegistrations.Add(static (services, config) => services.AddCadenceProductModule<TModule>(config));
        return this;
    }

    /// <summary>Registers an already-instantiated <see cref="ICadenceProductModule"/>.</summary>
    public SingleProductTestHostBuilder AddModule(ICadenceProductModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _moduleRegistrations.Add((services, config) =>
        {
            services.AddCadenceProductModules(config, [module.GetType().Assembly]);
        });
        return this;
    }

    /// <summary>Adds a custom service configuration callback executed after Core GxP and module registration.</summary>
    public SingleProductTestHostBuilder ConfigureServices(Action<IServiceCollection, IConfiguration> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigurators.Add(configure);
        return this;
    }

    /// <summary>Adds a custom service configuration callback executed after Core GxP and module registration.</summary>
    public SingleProductTestHostBuilder ConfigureServices(Action<IServiceCollection> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _serviceConfigurators.Add((services, _) => configure(services));
        return this;
    }

    /// <summary>Adds a custom middleware configuration callback executed after security and module middleware.</summary>
    public SingleProductTestHostBuilder ConfigureApp(Action<WebApplication> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _appConfigurators.Add(configure);
        return this;
    }

    /// <summary>Maps additional endpoints on the test host after module endpoints.</summary>
    public SingleProductTestHostBuilder MapEndpoints(Action<IEndpointRouteBuilder> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        _endpointConfigurators.Add(map);
        return this;
    }

    /// <summary>Preserves a specific <c>IHostedService</c> implementation type when <see cref="RemoveBackgroundHostedServices"/> is enabled.</summary>
    public SingleProductTestHostBuilder PreserveHostedService<THostedService>()
    {
        _preservedHostedServices.Add(typeof(THostedService));
        return this;
    }

    internal async Task<SingleProductTestHost> BuildAndStartAsync(CancellationToken cancellationToken)
    {
        TestHostFactoryTimeout.EnsureDefaultTimeout();

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = EnvironmentName,
        });

        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(_settings);

        builder.Services.AddSingleton(Clock);
        builder.Services.AddSingleton(GxPClock);
        builder.Services.AddProblemDetails();
        builder.Services.AddCadenceSecurity();
        builder.Services.AddCadenceCoreGxP();

        builder.Services.ConfigureHttpJsonOptions(static options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
        });

        foreach (Action<IServiceCollection, IConfiguration> registerModule in _moduleRegistrations)
        {
            registerModule(builder.Services, builder.Configuration);
        }

        if (EnableMassTransit)
        {
            builder.Services.AddMassTransit(bus =>
            {
                bus.ConfigureCadenceProductModules(builder.Services, builder.Configuration);
                bus.UsingInMemory(static (context, cfg) => cfg.ConfigureEndpoints(context));
            });
        }

        if (SuppressNoisyFrameworkLogs)
        {
            builder.Services.AddLogging(static logging =>
            {
                logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                logging.AddFilter("MassTransit", LogLevel.None);
            });
        }

        foreach (Action<IServiceCollection, IConfiguration> configureServices in _serviceConfigurators)
        {
            configureServices(builder.Services, builder.Configuration);
        }

        if (RemoveBackgroundHostedServices)
        {
            builder.Services.RemoveBackgroundHostedServices([.. _preservedHostedServices]);
        }

        WebApplication app = builder.Build();
        app.UseExceptionHandler();
        app.UseCadenceSecurity();
        app.UseCadenceProductModules();

        foreach (Action<WebApplication> configureApp in _appConfigurators)
        {
            configureApp(app);
        }

        app.MapCadenceProductModules();

        foreach (Action<IEndpointRouteBuilder> mapEndpoints in _endpointConfigurators)
        {
            mapEndpoints(app);
        }

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        return new SingleProductTestHost(app);
    }
}

/// <summary>
/// Lightweight in-memory ASP.NET Core <see cref="TestServer"/> host for single-product module endpoint tests,
/// decoupling product suites from <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class SingleProductTestHost : IAsyncDisposable, IDisposable
{
    private readonly WebApplication _app;
    private bool _disposed;

    internal SingleProductTestHost(WebApplication app)
    {
        _app = app;
        Server = app.GetTestServer();
    }

    /// <summary>Root service provider of the started test host.</summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>Underlying ASP.NET Core <see cref="TestServer"/>.</summary>
    public TestServer Server { get; }

    /// <summary>Canonical snake_case JSON options matching <c>Cadence.Platform.Host</c>.</summary>
    public static JsonSerializerOptions PlatformJsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>Boots a lightweight single-product test host wired with <typeparamref name="TModule"/>.</summary>
    public static Task<SingleProductTestHost> StartAsync<TModule>(
        Action<SingleProductTestHostBuilder>? configure = null,
        CancellationToken cancellationToken = default)
        where TModule : class, ICadenceProductModule, new()
    {
        var builder = new SingleProductTestHostBuilder().AddModule<TModule>();
        configure?.Invoke(builder);
        return builder.BuildAndStartAsync(cancellationToken);
    }

    /// <summary>Boots a lightweight single-product test host configured via <paramref name="configure"/>.</summary>
    public static Task<SingleProductTestHost> StartAsync(
        Action<SingleProductTestHostBuilder> configure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new SingleProductTestHostBuilder();
        configure(builder);
        return builder.BuildAndStartAsync(cancellationToken);
    }

    /// <summary>Creates an unsigned <see cref="HttpClient"/> talking directly to the in-memory <see cref="TestServer"/>.</summary>
    public HttpClient CreateClient() => Server.CreateClient();

    /// <summary>
    /// Creates an <see cref="HttpClient"/> whose requests are signed with gateway HMAC headers for
    /// <paramref name="identity"/> (or <see cref="TestSecurityContext.DefaultIdentity"/>).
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
}
