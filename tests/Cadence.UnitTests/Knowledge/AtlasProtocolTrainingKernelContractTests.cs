using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Application;
using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Core.Domain;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Knowledge;

/// <summary>
/// Live HTTP wire-contract tests wiring the real <see cref="HttpKnowledgeKernelTrustClient"/> directly against
/// <c>Cadence.Kernel.Host</c> (<see cref="KernelTrustEndpoints"/>, <see cref="KernelProtocolGovernanceEndpoints"/>,
/// <see cref="KernelCommandPipeline"/>, and <see cref="AuthorityEvaluator"/>) without substituting
/// <see cref="InMemoryKnowledgeKernelTrustClient"/>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasProtocolTrainingKernelContractTests : IDisposable
{
    private const string StudyCode = "CARDIO-2026";
    private const string SiteCode = "SITE-101";
    private const string CrcUserId = "crc-1";

    private static readonly DateTimeOffset T0 = new(2026, 10, 15, 9, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions SnakeJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly string[] CaptureGatedCapabilities =
    [
        "participant.screen",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
    ];

    private static readonly TenantId Tenant =
        TenantId.FromGuid(DeterministicTenantCodeResolver.ComputeDeterministicGuid(TestSecurityContext.TenantCode));

    private readonly FakeClock _clock = new(T0);
    private readonly InMemoryContractKernelStore _store;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public AtlasProtocolTrainingKernelContractTests()
    {
        _store = new InMemoryContractKernelStore(Tenant, _clock);
    }

    public void Dispose() => _host?.Dispose();

    [Fact]
    [GxPRequirement("PRD-TRN-004")]
    [KernelRule("K-AUTH-5")]
    [KernelRule("K-AUTH-6")]
    public async Task CompleteAssignment_OverHttpToKernelHost_RecordsProtocolTrainingQualificationAndUnlocksCaptureForTrainedVersionOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var v1Id = _store.SeedApprovedProtocolVersion(1, parentId: null);
        var v2Id = _store.SeedApprovedProtocolVersion(2, parentId: v1Id);
        var crcActor = Actor.Person(CrcUserId);

        _store.GrantRole(crcActor, "SITE_CRC", CaptureGatedCapabilities, AuthorityScope.StudySite(_store.StudySiteId));
        _store.SeedCaptureTrainingRequirements(v1Id);

        using var httpClient = CreateFactory().CreateClient();
        var trustClient = CreateHttpTrustClient(httpClient);
        var etmfClient = new InMemoryEtmfTrainingIngestClient();

        using var db = CreateKnowledgeDbContext(nameof(CompleteAssignment_OverHttpToKernelHost_RecordsProtocolTrainingQualificationAndUnlocksCaptureForTrainedVersionOnly));
        var service = new TrainingCurriculumService(db, new KnowledgeUnitOfWork(db), trustClient, etmfClient, _clock);
        var evaluator = new AuthorityEvaluator(_store, new KernelAuthorityOptions(new HashSet<string>([TrustOperators.KnowledgeTrainingOperator.Id])));
        var siteRef = NodeRef.For(_store.StudySiteId);

        // 1. Before training, all six capture capabilities are denied under K-AUTH-6 for Protocol v1.
        foreach (string capability in CaptureGatedCapabilities)
        {
            var denied = await evaluator.EvaluateAsync(
                new AuthorizationRequest(crcActor, Tenant, new Capability(capability, VerbClass.Execute), siteRef, T0, T0),
                ct);
            denied.Permitted.Should().BeFalse($"untrained CRC must be denied {capability}");
            denied.Conditions.Should().Contain(c =>
                !c.Met
                && c.Code == AuthorityEvaluator.QualificationCondition
                && c.Description.Contains("protocol version 1", StringComparison.Ordinal));
        }

        // 2. Complete Protocol v1 curriculum in Atlas over real HTTP to Core.
        await SeedCurriculumAndAssignmentAsync(db, "curr-v1", "asn-v1", "1.0", 1, ct);
        var v1Result = await service.CompleteAssignmentAsync(
            "asn-v1",
            CreatePassingCompletionRequest("Completed Protocol v1.0 training"),
            CreateSignedCrcContext(),
            ct);

        var v1Completed = v1Result.Should().BeOfType<Ok<CompleteTrainingAssignmentResponse>>().Which.Value!;
        v1Completed.KernelQualificationRef.Should().StartWith("qualification:");

        var v1Qual = _store.ReadAll<Qualification>().Should().ContainSingle().Subject;
        v1Qual.Kind.Should().Be(QualificationKind.ProtocolTraining);
        v1Qual.Code.Should().Be("protocol_training");
        v1Qual.Holder.Should().Be(crcActor);
        v1Qual.ProtocolVersionId.Should().Be(v1Id);

        // 3. All six Folio capture capabilities now pass K-AUTH-5/K-AUTH-6 for Protocol v1.
        foreach (string capability in CaptureGatedCapabilities)
        {
            var permitted = await evaluator.EvaluateAsync(
                new AuthorizationRequest(crcActor, Tenant, new Capability(capability, VerbClass.Execute), siteRef, T0, T0),
                ct);
            permitted.Permitted.Should().BeTrue($"v1-trained CRC must be permitted {capability}");
        }

        // 4. Blueprint approves Protocol v2 amendment -> capture requirements bind to v2 -> v1-only CRC is denied under K-AUTH-6.
        _store.SeedCaptureTrainingRequirements(v2Id);
        foreach (string capability in CaptureGatedCapabilities)
        {
            var deniedV2 = await evaluator.EvaluateAsync(
                new AuthorizationRequest(crcActor, Tenant, new Capability(capability, VerbClass.Execute), siteRef, T0, T0),
                ct);
            deniedV2.Permitted.Should().BeFalse($"v1-only CRC must be denied {capability} after v2 amendment");
            deniedV2.Conditions.Should().Contain(c =>
                !c.Met
                && c.Code == AuthorityEvaluator.QualificationCondition
                && c.Description.Contains("protocol version 2", StringComparison.Ordinal));
        }

        // 5. Completing the v2 amendment curriculum in Atlas records a v2-bound ProtocolTraining qualification and unlocks capture.
        await SeedCurriculumAndAssignmentAsync(db, "curr-v2", "asn-v2", "2.0", 2, ct);
        var v2Result = await service.CompleteAssignmentAsync(
            "asn-v2",
            CreatePassingCompletionRequest("Completed Protocol v2.0 amendment training"),
            CreateSignedCrcContext(),
            ct);
        v2Result.Should().BeOfType<Ok<CompleteTrainingAssignmentResponse>>();

        _store.ReadAll<Qualification>().Should().Contain(q =>
            q.Kind == QualificationKind.ProtocolTraining && q.ProtocolVersionId == v2Id);

        foreach (string capability in CaptureGatedCapabilities)
        {
            var permittedV2 = await evaluator.EvaluateAsync(
                new AuthorizationRequest(crcActor, Tenant, new Capability(capability, VerbClass.Execute), siteRef, T0, T0),
                ct);
            permittedV2.Permitted.Should().BeTrue($"v2-trained CRC must be permitted {capability}");
        }
    }

    [Theory]
    [InlineData("Training", StudyCode, null, false, false)]
    [InlineData("Training", null, 1, false, false)]
    [InlineData("Training", StudyCode, 1, false, false)]
    [InlineData("Training", null, null, true, false)]
    [InlineData("Training", null, null, false, true)]
    [InlineData(null, StudyCode, null, false, false)]
    [InlineData("Credential", StudyCode, null, false, false)]
    [InlineData("Certificate", null, 1, false, false)]
    [KernelRule("K-AUTH-5")]
    public async Task RecordQualification_NonProtocolTrainingWithProtocolVersionSelectors_Returns422ProtocolVersionMismatch(
        string? kind,
        string? studyCode,
        int? protocolVersionNumber,
        bool includeProtocolVersionId,
        bool includeProtocolVersionRef)
    {
        var ct = TestContext.Current.CancellationToken;
        var v1Id = _store.SeedApprovedProtocolVersion(1, parentId: null);
        var evidenceVersionId = _store.SeedTrainingRecordArtifactVersion();

        using var client = CreateOperatorClient();
        var payload = new Dictionary<string, object?>
        {
            ["holder_id"] = CrcUserId,
            ["holder_kind"] = "Person",
            ["kind"] = kind,
            ["code"] = "protocol_training",
            ["evidence_ref"] = NodeRef.For(evidenceVersionId).ToString(),
            ["study_code"] = studyCode,
            ["protocol_version_number"] = protocolVersionNumber,
            ["protocol_version_id"] = includeProtocolVersionId ? v1Id.Value : null,
            ["protocol_version_ref"] = includeProtocolVersionRef ? NodeRef.For(v1Id).ToString() : null,
            ["valid_from"] = T0,
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/qualifications")
        {
            Content = JsonContent.Create(payload, options: SnakeJson),
        };
        req.Headers.Add("Idempotency-Key", $"mismatch-{Guid.NewGuid():N}");
        req.Headers.Add(GatewayHeaders.ChangeReason, "Contract test non-protocol training with selector");

        using var response = await client.SendAsync(req, ct);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        string body = await response.Content.ReadAsStringAsync(ct);
        body.Should().Contain(QualificationErrors.ProtocolVersionMismatch.Code);
        _store.ReadAll<Qualification>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Training")]
    [InlineData(null)]
    [KernelRule("K-AUTH-5")]
    public async Task RecordQualification_GeneralTrainingWithoutProtocolVersionSelectors_SucceedsWithNullProtocolVersion(string? kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var evidenceVersionId = _store.SeedTrainingRecordArtifactVersion();

        using var client = CreateOperatorClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/qualifications")
        {
            Content = JsonContent.Create(new
            {
                holderId = CrcUserId,
                holderKind = "Person",
                kind,
                code = "gcp_training",
                evidenceRef = NodeRef.For(evidenceVersionId).ToString(),
                validFrom = T0,
            }, options: SnakeJson),
        };
        req.Headers.Add("Idempotency-Key", $"general-training-{Guid.NewGuid():N}");
        req.Headers.Add(GatewayHeaders.ChangeReason, "Record general GCP training");

        using var response = await client.SendAsync(req, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(SnakeJson, ct);
        json.GetProperty("kind").GetString().Should().Be(nameof(QualificationKind.Training));
        json.GetProperty("protocol_version_id").ValueKind.Should().Be(JsonValueKind.Null);
        json.GetProperty("protocol_version_ref").ValueKind.Should().Be(JsonValueKind.Null);

        var stored = _store.ReadAll<Qualification>().Should().ContainSingle().Subject;
        stored.Kind.Should().Be(QualificationKind.Training);
        stored.ProtocolVersionId.Should().BeNull();
    }

    [Fact]
    public async Task HttpKnowledgeKernelTrustClient_ThrowsInvalidOperationException_WhenCoreReturnsProtocolTrainingWithoutProtocolVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new StubKernelHttpHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.test") };
        var trustClient = CreateHttpTrustClient(httpClient);

        Func<Task> act = () => trustClient.RegisterTrainingQualificationAsync(
            Tenant,
            TestSecurityContext.TenantCode,
            StudyCode,
            protocolVersionNumber: 1,
            qualificationCode: "protocol_training",
            holderId: CrcUserId,
            title: "TMF 05.02.04 Certificate",
            sha256Hex: "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            sizeBytes: 1024,
            etmfDocumentId: "DOC-050204-0001",
            completedAt: T0,
            reasonForChange: "Completed Protocol v1.0 training",
            idempotencyKey: "stub-missing-pv",
            ct);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*protocol version*");
        handler.RecordedQualificationKind.Should().Be(nameof(QualificationKind.ProtocolTraining));
    }

    private WebApplicationFactory<Cadence.Kernel.Host.Program> CreateFactory() =>
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseTestGatewaySecret().UseTestBiometricLivenessKey().UseTestPostgresConnectionString();
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(T0));
                services.RemoveAll<ITenantDirectory>();
                services.AddSingleton<ITenantDirectory>(_store);
                services.RemoveAll<IAuthorityStore>();
                services.AddSingleton<IAuthorityStore>(_store);
                services.RemoveAll<IStudyDirectory>();
                services.AddSingleton<IStudyDirectory>(_store);
                services.RemoveAll<IProtocolVersionReader>();
                services.AddSingleton<IProtocolVersionReader>(_store);
                services.RemoveAll<ITenantEntitlementReader>();
                services.AddSingleton<ITenantEntitlementReader>(_store);
                services.RemoveAll<ITenantResidencyReader>();
                services.AddSingleton<ITenantResidencyReader>(_store);
                services.RemoveAll<IKernelUnitOfWorkFactory>();
                services.AddSingleton<IKernelUnitOfWorkFactory>(_store);

                foreach (var hosted in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                {
                    services.Remove(hosted);
                }
            });
        });

    private HttpClient CreateOperatorClient()
    {
        var identity = new GatewayIdentity(
            UserId: TrustOperators.KnowledgeTrainingOperator.Id,
            Roles: ["service"],
            SiteIds: [],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: null,
            StudyIds: ["*"],
            TenantReadOnly: false,
            ProductFamilies:
            [
                nameof(ProductFamily.Blueprint),
                nameof(ProductFamily.Capture),
                nameof(ProductFamily.Orbit),
                nameof(ProductFamily.Assure),
            ]);
        return CreateFactory().CreateDefaultClient(new ClockSigningHandler(identity, _clock));
    }

    private HttpKnowledgeKernelTrustClient CreateHttpTrustClient(HttpClient httpClient) =>
        new(
            httpClient,
            new StaticOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
            {
                GatewaySecret = TestSecurityContext.GatewaySecret,
            }),
            _clock);

    private static KnowledgeDbContext CreateKnowledgeDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
            .UseInMemoryDatabase($"{dbName}-{Guid.NewGuid():N}")
            .Options;
        var db = new KnowledgeDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private async Task SeedCurriculumAndAssignmentAsync(
        KnowledgeDbContext db,
        string curriculumId,
        string assignmentId,
        string protocolVersion,
        int protocolVersionNumber,
        CancellationToken ct)
    {
        db.TrainingCurricula.Add(new TrainingCurriculum
        {
            Id = curriculumId,
            StudyId = new KernelStudyCode(StudyCode),
            ProtocolVersion = protocolVersion,
            ProtocolVersionNumber = protocolVersionNumber,
            QualificationCode = "protocol_training",
            PassingScore = 1.0,
            Title = $"Protocol v{protocolVersion} Curriculum",
            QuizQuestionsJson = JsonSerializer.Serialize(new List<TrainingQuizQuestionDto>
            {
                new(
                    "q1",
                    "Confirm protocol version understanding",
                    [new TrainingQuizOptionDto("a", "Incorrect"), new TrainingQuizOptionDto("b", "Correct")],
                    "b"),
            }),
            IsActive = true,
            CreatedAt = _clock.UtcNow,
        });
        db.TrainingAssignments.Add(new TrainingAssignment
        {
            Id = assignmentId,
            CurriculumId = curriculumId,
            StudyId = new KernelStudyCode(StudyCode),
            SiteId = new KernelSiteCode(SiteCode),
            UserId = CrcUserId,
            UserName = "Sarah Jenkins",
            UserRole = RoleNormalization.ROLE_CRC,
            Status = "PENDING",
            CreatedAt = _clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }

    private static CompleteTrainingAssignmentRequest CreatePassingCompletionRequest(string reason) =>
        new(
            QuizAnswers: [new QuizAnswerDto("q1", "b")],
            TimeSpentSeconds: 180,
            SignaturePayload: new SignaturePayloadDto(
                "I have read, understood, and agree to follow this protocol",
                reason));

    private static DefaultHttpContext CreateSignedCrcContext()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers[GatewayHeaders.TenantId] = TestSecurityContext.TenantCode;
        httpContext.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = CrcUserId,
            Roles = [RoleNormalization.ROLE_CRC],
            AssignedStudies = [StudyCode],
            AssignedSites = [SiteCode],
        };
        httpContext.Items[ElectronicSignatureEndpointFilter.VerifiedTokenItemKey] =
            new System.IdentityModel.Tokens.Jwt.JwtSecurityToken();
        return httpContext;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class ClockSigningHandler(GatewayIdentity identity, IClock clock) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? changeReason = request.Headers.TryGetValues(GatewayHeaders.ChangeReason, out var values)
                ? values.FirstOrDefault()
                : identity.ChangeReason;
            var effective = identity with { ChangeReason = changeReason };
            foreach (var header in effective.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret)))
            {
                request.Headers.Remove(header.Key);
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubKernelHttpHandler : HttpMessageHandler
    {
        public string? RecordedQualificationKind { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/artifacts", StringComparison.Ordinal))
            {
                var artifactVersionId = ArtifactVersionId.New();
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { latest_version_ref = NodeRef.For(artifactVersionId).ToString() }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (path.EndsWith("/qualifications", StringComparison.Ordinal))
            {
                string raw = await request.Content!.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(raw);
                RecordedQualificationKind = doc.RootElement.TryGetProperty("kind", out var kindProp)
                    ? kindProp.GetString()
                    : null;

                var qualId = QualificationId.New();
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new
                        {
                            @ref = NodeRef.For(qualId).ToString(),
                            qualification_id = qualId.Value,
                            protocol_version_id = (Guid?)null,
                            protocol_version_ref = (string?)null,
                        }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed class InMemoryContractKernelStore :
        IKernelUnitOfWorkFactory,
        ITenantDirectory,
        ITenantEntitlementReader,
        ITenantResidencyReader,
        IAuthorityStore,
        IStudyDirectory,
        IProtocolVersionReader
    {
        private readonly TenantId _tenant;
        private readonly IClock _clock;
        private readonly Dictionary<(Type Type, object Id), AggregateRootBase> _entities = [];
        private readonly Dictionary<string, IdempotentOutcome> _idempotency = new(StringComparer.Ordinal);
        private readonly List<Role> _roles = [];
        private readonly List<Grant> _grants = [];
        private readonly List<QualificationRequirement> _requirements = [];

        public InMemoryContractKernelStore(TenantId tenant, IClock clock)
        {
            _tenant = tenant;
            _clock = clock;
            SponsorId = OrganizationId.New();
            StudyId = StudyId.New();
            SiteId = SiteId.New();
            StudySiteId = StudySiteId.New();

            Store(new Organization(SponsorId, tenant, "CADENCE-PHARMA", "Cadence Pharma", OrganizationKind.Sponsor, "seed", "Seed sponsor"));
            Store(new Study(StudyId, tenant, SponsorId, StudyCode, "Cardio Outcome Study", "Phase 3", "seed", "Seed study"));
            Store(new Site(SiteId, tenant, SponsorId, SiteCode, "Boston Clinical Site", "US", "seed", "Seed site"));
            Store(new StudySite(StudySiteId, tenant, StudyId, SiteId, "Active", "seed", "Seed study site"));
        }

        public OrganizationId SponsorId { get; }

        public StudyId StudyId { get; }

        public SiteId SiteId { get; }

        public StudySiteId StudySiteId { get; }

        public void GrantRole(Actor grantee, string code, string[] capabilities, AuthorityScope scope)
        {
            var role = Role.Define(RoleId.New(), _tenant, code, code, capabilities).Value!;
            _roles.Add(role);
            var grant = Grant.Issue(
                GrantId.New(),
                _tenant,
                grantee,
                capability: null,
                roleId: role.Id,
                scope: scope,
                validFrom: T0.AddDays(-1),
                validTo: null,
                withGrantOption: false,
                parentGrantId: null,
                issuedBy: Actor.ServiceAccount("seed"),
                recordedAt: T0.AddDays(-1)).Value!;
            _grants.Add(grant);
        }

        public ProtocolVersionId SeedApprovedProtocolVersion(int number, ProtocolVersionId? parentId)
        {
            var id = ProtocolVersionId.New();
            ProtocolVersion pv;
            if (parentId is { } parent)
            {
                var parentVersion = Find<ProtocolVersion>(parent)!;
                pv = ProtocolVersion.Fork(
                    parentVersion,
                    id,
                    number,
                    new ProtocolAmendment(
                        $"Amendment {number}",
                        "Safety window update",
                        AmendmentClassification.Substantial,
                        "Updates visit schedule and safety window",
                        ["visit.week12"],
                        TransitionPolicy.RequiresReconsent)).Value!;
            }
            else
            {
                pv = ProtocolVersion.CreateFirst(id, _tenant, StudyId, ProtocolDesignSamples.Minimal).Value!;
            }

            pv.SubmitForReview();
            pv.Approve(AttestationId.New());
            Store(pv);
            return id;
        }

        public ArtifactVersionId SeedTrainingRecordArtifactVersion()
        {
            var versionId = ArtifactVersionId.New();
            var artifact = Artifact.Register(
                ArtifactId.New(),
                _tenant,
                ArtifactKind.TrainingRecord,
                StudyId,
                "Seed GCP Training Certificate",
                versionId,
                new ArtifactContent(
                    "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    2048,
                    "application/pdf",
                    "etmf://05.02.04/SEED-001"),
                _clock.UtcNow).Value!;
            Store(artifact);
            return versionId;
        }

        public void SeedCaptureTrainingRequirements(ProtocolVersionId protocolVersionId)
        {
            foreach (string capability in CaptureGatedCapabilities)
            {
                var req = QualificationRequirement.Define(
                    QualificationRequirementId.New(),
                    _tenant,
                    capability,
                    "protocol_training",
                    protocolVersionId,
                    AuthorityScope.Study(StudyId),
                    validFrom: T0.AddDays(-1),
                    validTo: null,
                    definedBy: Actor.ServiceAccount("blueprint"),
                    recordedAt: T0.AddDays(-1)).Value!;
                _requirements.Add(req);
            }
        }

        public IReadOnlyList<TAggregate> ReadAll<TAggregate>()
            where TAggregate : AggregateRootBase =>
            [.. _entities.Values.OfType<TAggregate>()];

        public IKernelCommandTransaction Begin(CommandExecution execution) =>
            new Transaction(this, execution);

        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(code, TestSecurityContext.TenantCode, StringComparison.Ordinal) ? (TenantId?)_tenant : null);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([.. _grants.Where(g => g.Grantee == actor)]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.SingleOrDefault(g => g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([.. _roles.Where(r => roles.Contains(r.Id))]);

        public Task<IReadOnlyDictionary<ProtocolVersionId, int>> ProtocolVersionNumbersAsync(
            TenantId tenant,
            IReadOnlyCollection<ProtocolVersionId> versions,
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<ProtocolVersionId, int> map = ReadAll<ProtocolVersion>()
                .Where(v => versions.Contains(v.Id))
                .ToDictionary(v => v.Id, v => v.Number);
            return Task.FromResult(map);
        }

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken)
        {
            if (resource.Kind == NodeKinds.Study && StudyId.FromGuid(resource.Id) == StudyId)
            {
                return Task.FromResult(new ScopePath(SponsorId, StudyId));
            }

            if (resource.Kind == NodeKinds.StudySite && StudySiteId.FromGuid(resource.Id) == StudySiteId)
            {
                return Task.FromResult(new ScopePath(SponsorId, StudyId, "US", StudySiteId));
            }

            return Task.FromResult(ScopePath.TenantWide);
        }

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([.. ReadAll<Qualification>().Where(q => q.TenantId == tenant && q.Holder == actor)]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([.. _requirements.Where(r => r.TenantId == tenant && string.Equals(r.Capability, capability, StringComparison.Ordinal))]);

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>([ToStudyEntry()]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(studyId == StudyId ? ToStudyEntry() : null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Equals(studyCode, StudyCode, StringComparison.OrdinalIgnoreCase) ? ToStudyEntry() : null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([new(SponsorId, 1, "CADENCE-PHARMA", "Cadence Pharma", OrganizationKind.Sponsor)]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult(organizationId == SponsorId ? new OrganizationDirectoryEntry(SponsorId, 1, "CADENCE-PHARMA", "Cadence Pharma", OrganizationKind.Sponsor) : null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Equals(code, "CADENCE-PHARMA", StringComparison.OrdinalIgnoreCase) ? new OrganizationDirectoryEntry(SponsorId, 1, "CADENCE-PHARMA", "Cadence Pharma", OrganizationKind.Sponsor) : null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(TenantId tenant, string siteCode, OrganizationId? institutionId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>([
                .. ReadAll<ProtocolVersion>()
                    .Where(v => v.StudyId == study)
                    .OrderBy(v => v.Number)
                    .Select(ToSummary),
            ]);

        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult(Find<ProtocolVersion>(version) is { } found ? ToSummary(found) : null);

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(null);

        public Task<TenantEntitlementSnapshot> GetEntitlementsAsync(
            TenantId tenantId,
            DateTimeOffset asOf,
            CancellationToken cancellationToken,
            DateTimeOffset? knownAt = null) =>
            Task.FromResult(new TenantEntitlementSnapshot(
                tenantId,
                SubscriptionId.New(),
                CommercialTier.Complete,
                SubscriptionStatus.Active,
                StartedAt: T0.AddDays(-30),
                TrialEndsAt: null,
                IsReadOnly: false,
                ProductFamilies:
                [
                    ProductFamily.Blueprint,
                    ProductFamily.Capture,
                    ProductFamily.Orbit,
                    ProductFamily.Engage,
                    ProductFamily.Allocate,
                    ProductFamily.Vigil,
                    ProductFamily.Lens,
                    ProductFamily.Assure,
                ]));

        public Task<TenantResidency?> FindAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<TenantResidency?>(null);

        private StudyDirectoryEntry ToStudyEntry() =>
            new(StudyId, 1, StudyCode, "Cardio Outcome Study", "Phase 3", SponsorId, 1, "CADENCE-PHARMA", "Cadence Pharma", 1);

        private static ProtocolVersionSummary ToSummary(ProtocolVersion v) =>
            new(v.Id, v.StudyId, v.Number, v.ParentVersionId, v.Status, v.ContentHash, v.Amendment?.Intent, v.ApprovalAttestationId, v.WithdrawalReason);

        private TAggregate? Find<TAggregate>(object id)
            where TAggregate : AggregateRootBase =>
            _entities.TryGetValue((typeof(TAggregate), id), out var found) ? (TAggregate)found : null;

        private void Store(AggregateRootBase aggregate)
        {
            var id = aggregate.GetType().GetProperty("Id")!.GetValue(aggregate)!;
            _entities[(aggregate.GetType(), id)] = aggregate;
        }

        private sealed class Transaction(InMemoryContractKernelStore store, CommandExecution execution) : IKernelCommandTransaction, IKernelUnitOfWork
        {
            private readonly List<AggregateRootBase> _staged = [];

            public IKernelUnitOfWork Work => this;

            public Task<IdempotentOutcome?> FindPriorOutcomeAsync(CancellationToken cancellationToken) =>
                Task.FromResult(store._idempotency.TryGetValue($"{execution.Command.TenantId}:{execution.Command.IdempotencyKey}", out var prior) ? prior : null);

            public void RecordPermit(AuthorizationDecision permit)
            {
            }

            public void RecordProposalExecution(NodeRef proposal)
            {
            }

            public Task<CommitOutcome> CommitAsync(string resultJson, CancellationToken cancellationToken)
            {
                foreach (var aggregate in _staged)
                {
                    store.Store(aggregate);
                }

                store._idempotency[$"{execution.Command.TenantId}:{execution.Command.IdempotencyKey}"] =
                    new IdempotentOutcome(execution.RequestHash, resultJson);
                return Task.FromResult(CommitOutcome.Committed);
            }

            public Task RecordDenialAsync(AuthorizationDecision denial, CancellationToken cancellationToken) =>
                Task.CompletedTask;

            public Task RecordRefusalAsync(KernelError refusal, CancellationToken cancellationToken) =>
                Task.CompletedTask;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            public Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
                where TAggregate : AggregateRootBase =>
                Task.FromResult(store.Find<TAggregate>(id));

            public Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
                where TAggregate : AggregateRootBase =>
                Task.FromResult(store.Find<TAggregate>(id) is not null);

            public Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
                where TAggregate : AggregateRootBase =>
                Task.FromResult(store.Find<TAggregate>(id));

            public Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
                Expression<Func<TAggregate, bool>> filter,
                CancellationToken cancellationToken)
                where TAggregate : AggregateRootBase
            {
                var compiled = filter.Compile();
                return Task.FromResult<IReadOnlyList<TAggregate>>([.. store.ReadAll<TAggregate>().Where(compiled)]);
            }

            public Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
                where TAggregate : AggregateRootBase =>
                Task.CompletedTask;

            public Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken) =>
                Task.CompletedTask;

            public Task ShareScopesAsync(IReadOnlyList<NodeRef> scopes, CancellationToken cancellationToken) =>
                Task.CompletedTask;

            public Task LockScopeAsync(NodeRef scope, CancellationToken cancellationToken) =>
                Task.CompletedTask;

            public void Add(AggregateRootBase aggregate) => _staged.Add(aggregate);

            public void Raise(object domainEvent, DateTimeOffset? occurredValid = null)
            {
            }

            public void LinkInput(NodeRef input, LineageEdgeKind kind, DateTimeOffset? validFrom = null, NodeRef? target = null)
            {
            }

            public void IncludePart(NodeRef part, bool newVersion)
            {
            }

            public void LinkPart(NodeRef from, NodeRef to, LineageEdgeKind kind)
            {
            }
        }
    }
}
