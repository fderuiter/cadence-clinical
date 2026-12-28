using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Vigil.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Sends real requests to every capability-guarded route the Platform Host maps, as a caller whose token lists two studies
/// and who holds each capability in only one of them. A route a product adds later is covered without a new test.
/// </summary>
public sealed class GxPGuardedRouteSweepTests : IAsyncLifetime
{
    private const string Actor = "sweep-user";
    private const string TenantCode = "sweep";

    private static readonly string[] StudyNames =
        ["scopeKey", "scope_key", "studyKey", "study_key", "studyId", "study_id", "studyCode", "study_code"];

    private static readonly string[] Products = ["allocate", "assure", "atlas", "beacon", "blueprint", "core", "folio", "lens", "vigil"];

    private readonly Guid _own = Guid.CreateVersion7();
    private readonly Guid _foreign = Guid.CreateVersion7();
    private readonly Guid _site = Guid.CreateVersion7();
    private BootedHost _host = null!;
    private HttpClient _client = null!;
    private IReadOnlyList<GxPGuardedRoute> _routes = [];

    public ValueTask InitializeAsync()
    {
        string database = Guid.NewGuid().ToString("N");
        _host = ServiceHosts.All["platform-host"](services =>
        {
            CadenceDatabaseExtensions.AddCadenceInMemoryTenancy(services, new DeterministicTenantCodeResolver());
            services.ReplaceWithInMemoryDbContext<AllocateDbContext>("allocate" + database);
            services.ReplaceWithInMemoryDbContext<AssureDbContext>("assure" + database);
            services.ReplaceWithInMemoryDbContext<AtlasDbContext>("atlas" + database);
            services.ReplaceWithInMemoryDbContext<BeaconDbContext>("beacon" + database);
            services.ReplaceWithInMemoryDbContext<BlueprintDbContext>("blueprint" + database);
            services.ReplaceWithInMemoryDbContext<CoreAuditDbContext>("audit" + database);
            services.ReplaceWithInMemoryDbContext<CoreSignatureTokenDbContext>("signatures" + database);
            services.ReplaceWithInMemoryDbContext<FolioDbContext>("folio" + database);
            services.ReplaceWithInMemoryDbContext<LensDbContext>("lens" + database);
            services.ReplaceWithInMemoryDbContext<VigilDbContext>("vigil" + database);
        });
        _client = _host.CreateSignedClient(TestSecurityContext.Identity(Actor, "sysadmin") with
        {
            TenantId = TenantCode,
            StudyIds = [_own.ToString("D"), _foreign.ToString("D")],
            SiteIds = ["*"],
            ChangeReason = "Scope sweep",
        });
        _routes = GxPGuardedRoute.All(_host.Endpoints, _host.Services);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task OwnStudy_PassesTheCheck_OnEveryRouteThatNamesOne()
    {
        GrantEverywhere(_own.ToString("D"));
        var refused = new List<string>();
        List<GxPGuardedRoute> named = [.. _routes.Where(static r => r.NamesStudyDirectly)];
        foreach (GxPGuardedRoute route in named)
        {
            bool canRepeatSite = route.Slots.Any(static s => !s.IsStudy);
            if (await IsRefused(route.Build(Own))
                || (canRepeatSite && await IsRefused(route.Build(s => s.IsGeneric ? _site : Own(s)))))
            {
                refused.Add(route.ToString());
            }
        }

        string.Join('\n', refused).Should().BeEmpty("a caller working in their own study is not blocked");
        named.Select(static r => r.Product).Distinct().Should().BeEquivalentTo(Products);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task ForeignStudy_IsRefused_InEveryPlaceARouteReadsOne_WhateverElseTheRequestNames()
    {
        GrantEverywhere(_own.ToString("D"));
        var reached = new List<string>();
        foreach (GxPGuardedRoute route in _routes)
        {
            foreach (GuardedScopeSlot foreign in route.StudySlots)
            {
                if (!await IsRefused(route.Build(s => s == foreign ? _foreign : Own(s)))
                    || !await IsRefused(route.Build(s => s == foreign ? _foreign : Own(s), Unread(route))))
                {
                    reached.Add($"{route} by {foreign}");
                }
            }
        }

        string.Join('\n', reached).Should().BeEmpty("authority in one study never reaches another");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task RouteThatReadsNoStudy_IsNotOpenedByNamingOneItIgnores()
    {
        GrantEverywhere(_own.ToString("D"));
        var reached = new List<string>();
        List<GxPGuardedRoute> unnamed = [.. _routes.Where(static r => !r.NamesStudyDirectly)];
        foreach (GxPGuardedRoute route in unnamed)
        {
            if (!await IsRefused(route.Build(Own, Unread(route)), route.HasRecordCheck))
            {
                reached.Add(route.ToString());
            }
        }

        string.Join('\n', reached).Should().BeEmpty("a route that is not limited to a study needs tenant-wide authority");
        unnamed.Should().NotBeEmpty();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task TenantWideAuthority_PassesTheCheck_OnEveryRoute()
    {
        GrantEverywhere(scopeKey: null);
        var refused = new List<string>();
        foreach (GxPGuardedRoute route in _routes)
        {
            if (await IsRefused(route.Build(Own)))
            {
                refused.Add(route.ToString());
            }
        }

        string.Join('\n', refused).Should().BeEmpty("tenant-wide authority covers every study");
        _routes.Select(static r => r.Product).Distinct().Should().BeEquivalentTo(Products);
    }

    private Guid? Own(GuardedScopeSlot slot) => slot.IsStudy ? _own : _site;

    /// <summary>The caller's own study under every query name that <paramref name="route"/> does not read.</summary>
    private (string Name, string Value)[] Unread(GxPGuardedRoute route) =>
        [.. StudyNames
            .Where(name => !route.Slots.Any(s => s.Source == GuardedScopeSource.Query && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .Select(name => (name, _own.ToString("D")))];

    private void GrantEverywhere(string? scopeKey)
    {
        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenant = new ClinicalTenantId(DeterministicTenantCodeResolver.ComputeDeterministicGuid(TenantCode));
        foreach (string capability in _routes.Select(static r => r.Capability).Distinct())
        {
            store.Grant(tenant, Actor, capability, scopeKey);
        }
    }

    /// <summary>True for the shared check's own refusal, or for a missing record where the record's study is checked next.</summary>
    private async Task<bool> IsRefused(HttpRequestMessage request, bool orRecordNotFound = false)
    {
        try
        {
            using HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            return (response.StatusCode == HttpStatusCode.Forbidden
                    && body.Contains("Caller is not authorized for GxP capability", StringComparison.Ordinal))
                || (orRecordNotFound && response.StatusCode == HttpStatusCode.NotFound);
        }
        catch (Exception reachedHandler) when (reachedHandler is not OperationCanceledException)
        {
            // The in-memory store cannot run every handler's query. Failing there means the check let the request through.
            return false;
        }
    }
}
