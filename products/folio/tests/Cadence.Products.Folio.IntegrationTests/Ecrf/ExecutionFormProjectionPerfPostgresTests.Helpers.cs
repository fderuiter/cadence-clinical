using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Security.Authentication;
using Cadence.Standards;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionFormProjectionPerfPostgresTests
{
    private async Task<LibraryItemId> PinBenchRulePacksAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        var collectionPack = new RulePack(
            RuleAuthority.Sponsor,
            "Vitals Collection Edit Checks",
            [
                new Rule(
                    "VITAL-SYS-LT-DIA",
                    Version: 1,
                    RuleAuthority.Sponsor,
                    new SourceCitation("Protocol Edit Check Plan", "§4.1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Error,
                    new ComparisonExpression(ComparisonOperator.Less, new VariableExpression(Systolic), new VariableExpression(Diastolic)),
                    "Systolic BP is below diastolic BP.",
                    "Confirm vital signs against source chart.",
                    EffectivePeriod.Always),
                new Rule(
                    "BLIND-ARM-CHECK",
                    Version: 1,
                    RuleAuthority.Sponsor,
                    new SourceCitation("Protocol Edit Check Plan", "§4.2", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, "cs.dispense"),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(ComparisonOperator.Equal, new VariableExpression("item.arm"), new LiteralExpression(RuleValue.FromText("Arm A"))),
                    "Treatment arm check.",
                    "Verify kit assignment.",
                    EffectivePeriod.Always),
            ]);

        var sdtmig = await _scenario.OkAsync(
            new RegisterStandardVersion(
                tenant,
                StandardVersionId.New(),
                StandardSeeds.LoadAll().Single(s => s.Package.StandardCode == "SDTMIG").Package,
                null,
                FolioEcrfScenario.Key(),
                "Register SDTMIG"),
            ct);
        var sdtmigHash = (await fixture.Standards.FindStandardVersionAsync(tenant, sdtmig, ct))!.ContentHash;
        var stdApproval = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.StandardVersion, sdtmig.Value, sdtmigHash)),
            ct);
        await _scenario.OkAsync(new ApproveStandardVersion(tenant, sdtmig, stdApproval, FolioEcrfScenario.Key(), "Approve SDTMIG"), ct);

        var pinnedPackId = LibraryItemId.New();
        var pinnedDraft = await _scenario.OkAsync(
            new DraftLibraryItem(tenant, pinnedPackId, LibraryItemKind.RulePack, "vitals-edit-checks", collectionPack.Title, RulePackJson.ToJson(collectionPack), [], FolioEcrfScenario.Key(), "Draft pinned pack"),
            ct);
        var packApproval = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, pinnedDraft.Id.Value, pinnedDraft.ContentHash)),
            ct);
        await _scenario.OkAsync(new ApproveLibraryItem(tenant, pinnedDraft.Id, packApproval, FolioEcrfScenario.Key(), "Approve pinned pack"), ct);
        await _scenario.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [sdtmig], [], [pinnedDraft.Id], FolioEcrfScenario.Key(), "Pin edit checks"),
            ct);

        var previewPackId = LibraryItemId.New();
        await _scenario.OkAsync(
            new DraftLibraryItem(tenant, previewPackId, LibraryItemKind.RulePack, "vitals-preview-checks", "Candidate Vitals Pack", RulePackJson.ToJson(collectionPack), [], FolioEcrfScenario.Key(), "Draft preview pack"),
            ct);
        return previewPackId;
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(fixture.Clock);
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<ICollectionInstanceRecords>();
                _recordsSpy = new DelegatingRecordsSpy(fixture.CollectionInstanceRecords);
                services.AddSingleton<ICollectionInstanceRecords>(_recordsSpy);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
            }));
        var client = _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }

    private async Task RelayOutboxAsync(TenantId tenant, CancellationToken ct)
    {
        for (var pass = 0; pass < 40; pass++)
        {
            await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
            await using var db = fixture.CreateAdminContext();
            var remaining = await db.OutboxMessages.AnyAsync(m => m.TenantId == tenant && m.DispatchedAt == null, ct);
            if (!remaining)
            {
                break;
            }

            await Task.Delay(20, ct);
        }
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri($"{FormEndpoints.RoutePrefix}{path}", UriKind.Relative));
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, FolioEcrfScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    /// <summary>
    /// Counts EF Core relational SQL commands executed during the active measurement window via <see cref="DiagnosticListener"/>.
    /// </summary>
    internal sealed class EfSqlCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private static readonly AsyncLocal<EfSqlCounter?> Current = new();
        private readonly ConcurrentQueue<string> _commands = new();
        private readonly IDisposable _subscription;
        private readonly List<IDisposable> _innerSubscriptions = [];
        private int _connectionsOpened;
        private volatile bool _disposed;

        private EfSqlCounter()
        {
            Current.Value = this;
            _subscription = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public int Count => _commands.Count;

        public int ConnectionsOpened => Volatile.Read(ref _connectionsOpened);

        public IReadOnlyCollection<string> Commands => _commands;

        public int SelectCount => _commands.Count(c =>
            c.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && !c.Contains("set_config(", StringComparison.OrdinalIgnoreCase));

        public static EfSqlCounter Start() => new();

        public void Reset()
        {
            _commands.Clear();
            Interlocked.Exchange(ref _connectionsOpened, 0);
        }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                lock (_innerSubscriptions)
                {
                    _innerSubscriptions.Add(value.Subscribe(this));
                }
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (_disposed || !ReferenceEquals(Current.Value, this))
            {
                return;
            }

            if (value.Key == RelationalEventId.CommandExecuted.Name
                && value.Value is CommandExecutedEventData data)
            {
                _commands.Enqueue(data.Command.CommandText);
            }
            else if (value.Key == RelationalEventId.ConnectionOpened.Name)
            {
                Interlocked.Increment(ref _connectionsOpened);
            }
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }

        public void Dispose()
        {
            _disposed = true;
            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = null;
            }

            _subscription.Dispose();
            lock (_innerSubscriptions)
            {
                foreach (var sub in _innerSubscriptions)
                {
                    sub.Dispose();
                }

                _innerSubscriptions.Clear();
            }
        }
    }

    internal sealed class DelegatingRecordsSpy(ICollectionInstanceRecords inner) : ICollectionInstanceRecords
    {
        private int _findCalls;
        private int _findHeaderCalls;
        private int _findScopeStateCalls;
        private int _listRecordsCalls;
        private int _listForStudyCalls;

        public int FindCalls => Volatile.Read(ref _findCalls);
        public int FindHeaderCalls => Volatile.Read(ref _findHeaderCalls);
        public int FindScopeStateCalls => Volatile.Read(ref _findScopeStateCalls);
        public int ListRecordsForEnrollmentCalls => Volatile.Read(ref _listRecordsCalls);
        public int ListForStudyCalls => Volatile.Read(ref _listForStudyCalls);

        public void Reset()
        {
            Interlocked.Exchange(ref _findCalls, 0);
            Interlocked.Exchange(ref _findHeaderCalls, 0);
            Interlocked.Exchange(ref _findScopeStateCalls, 0);
            Interlocked.Exchange(ref _listRecordsCalls, 0);
            Interlocked.Exchange(ref _listForStudyCalls, 0);
        }

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindAsync(tenant, instance, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Cadence.Kernel.Protocol.Design.ProtocolDesign? governingDesign,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindAsync(tenant, instance, governingDesign, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(TenantId tenant, CollectionInstanceId instance, bool unblinded, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, unblinded, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, canUnblindAsync, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Cadence.Kernel.Protocol.Design.ProtocolDesign? governingDesign,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, governingDesign, canUnblindAsync, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>> FindManyAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken) =>
            inner.FindManyAsync(tenant, instances, cancellationToken);

        public Task<CollectionInstanceHeader?> FindHeaderAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findHeaderCalls);
            return inner.FindHeaderAsync(tenant, instance, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>> FindHeadersAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken = default) =>
            inner.FindHeadersAsync(tenant, instances, cancellationToken);

        public Task<CollectionQueryTarget?> FindQueryTargetAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            ObservationId? observation = null,
            string? itemId = null,
            bool checkLocks = true,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findScopeStateCalls);
            return inner.FindQueryTargetAsync(tenant, instance, observation, itemId, checkLocks, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>> FindQueryTargetsAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            IReadOnlySet<EnrollmentId> unblindedEnrollments,
            CancellationToken cancellationToken = default) =>
            inner.FindQueryTargetsAsync(tenant, instances, unblindedEnrollments, cancellationToken);

        public Task<FormAttestationView?> FindAttestationAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            AttestationId attestation,
            CancellationToken cancellationToken = default) =>
            inner.FindAttestationAsync(tenant, instance, attestation, cancellationToken);

        public Task<FormAttestationView?> FindAttestationForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            AttestationId attestation,
            bool unblinded,
            ProtocolDesign? governingDesign = null,
            CancellationToken cancellationToken = default) =>
            inner.FindAttestationForReaderAsync(tenant, instance, attestation, unblinded, governingDesign, cancellationToken);

        public Task<CollectionInstanceScopeState?> FindScopeStateAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findScopeStateCalls);
            return inner.FindScopeStateAsync(tenant, instance, cancellationToken);
        }

        public Task<IReadOnlyList<CollectionRuleInput>> ListRuleInputsForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken = default) =>
            inner.ListRuleInputsForEnrollmentAsync(tenant, enrollment, cancellationToken);

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken) =>
            inner.ListForEnrollmentAsync(tenant, enrollment, cancellationToken);

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListRecordsForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _listRecordsCalls);
            return inner.ListRecordsForEnrollmentAsync(tenant, enrollment, cancellationToken);
        }

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListForStudyAsync(
            TenantId tenant,
            StudyId study,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _listForStudyCalls);
            return inner.ListForStudyAsync(tenant, study, cancellationToken);
        }

        public Task<IReadOnlyDictionary<ObservationId, int>> FindObservationRevisionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default) =>
            inner.FindObservationRevisionsAsync(tenant, observations, instances, cancellationToken);

        public Task<IReadOnlyDictionary<ObservationId, CollectionObservationProjection>> FindObservationProjectionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default) =>
            inner.FindObservationProjectionsAsync(tenant, observations, instances, cancellationToken);
    }
}
