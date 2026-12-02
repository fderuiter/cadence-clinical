using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Blueprint;

public sealed class BlueprintCompilerTests
{
    private static (BlueprintCompilerService Compiler, FakeGxPClock Clock, IGxPMerkleAuditService Audit) CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        var compiler = new BlueprintCompilerService(clock, audit);
        return (compiler, clock, audit);
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey, string actorId = "designer-bp-1") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_ReplayingIdenticalInputs_ProducesBitForBitIdenticalFingerprintAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, clock, audit) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var firstRequest = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"study":{"version":"1.0","name":"Oncology Phase 3"},"armCount":2}""",
            ["VISIT-SCREEN", "VISIT-DAY1", "VISIT-WEEK4"],
            ["EC-001", "EC-002"],
            "Initial protocol compilation");

        // Equivalent JSON with reordered keys/whitespace and reordered lists must produce identical fingerprint.
        var replayedRequest = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"armCount": 2, "study": {"name": "Oncology Phase 3", "version": "1.0"}}""",
            ["VISIT-WEEK4", "VISIT-SCREEN", "VISIT-DAY1"],
            ["EC-002", "EC-001"],
            "Deterministic replay verification");

        BlueprintCompilationArtifact first = await compiler.CompileProtocolAsync(caller, firstRequest, ct);
        clock.Advance(TimeSpan.FromMinutes(5));
        BlueprintCompilationArtifact replay = await compiler.CompileProtocolAsync(caller, replayedRequest, ct);

        first.BuildFingerprint.Should().HaveLength(64);
        replay.BuildFingerprint.Should().Be(first.BuildFingerprint);
        replay.ProtocolVersion.Should().Be("v1.0");
        replay.ScheduleOfActivitiesCount.Should().Be(3);
        replay.EditCheckCount.Should().Be(2);
        audit.VerifyChain(tenantKey).IsValid.Should().BeTrue();
        audit.VerifyChain(tenantKey).VerifiedCount.Should().Be(2);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task AnalyzeAmendmentImpact_IdentifiesBlastRadiusAndRegressions_WhilePreservingPriorEvidence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, audit) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var request = new AmendmentImpactRequest(
            tenantKey,
            studyKey,
            BaselineVersion: "v1.0",
            TargetVersion: "v2.0",
            BaselineVisits: ["VISIT-SCREEN", "VISIT-DAY1"],
            TargetVisits: ["VISIT-SCREEN", "VISIT-DAY1", "VISIT-WEEK8"],
            BaselineForms: ["DM", "VS", "AE"],
            TargetForms: ["DM", "VS", "AE", "LAB"],
            BaselineEditChecks: ["EC-001", "EC-002"],
            TargetEditChecks: ["EC-001", "EC-002", "EC-003"],
            RegressionCases:
            [
                new EditCheckRegressionCase("EC-001", "VS", ExpectedTriggered: true, ObservedTriggered: true),
                new EditCheckRegressionCase("EC-002", "AE", ExpectedTriggered: true, ObservedTriggered: false),
            ],
            ReasonForChange: "Protocol Amendment 1 impact analysis");

        AmendmentBlastRadiusReport report = await compiler.AnalyzeAmendmentImpactAsync(caller, request, ct);

        report.AffectedVisits.Should().Equal("VISIT-WEEK8");
        report.AffectedForms.Should().Equal("AE", "LAB");
        report.AffectedEditChecks.Should().Equal("EC-002", "EC-003");
        report.RegressedRuleIds.Should().Equal("EC-002");
        report.PreservesPriorEvidence.Should().BeTrue();
        report.AuditBlockHash.Should().NotBeNullOrWhiteSpace();
        audit.VerifyChain(tenantKey).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task CompileProtocol_CrossTenantCaller_IsRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _) = CreateSut();
        ClinicalTenantId callerTenant = ClinicalTenantId.New();
        ClinicalTenantId targetTenant = ClinicalTenantId.New();

        var request = new BlueprintCompilationRequest(
            targetTenant,
            ClinicalStudyId.New(),
            "v1.0",
            """{"study":"cross-tenant"}""",
            ["VISIT-1"],
            ["EC-1"],
            "Cross-tenant attempt");

        Func<Task> act = () => compiler.CompileProtocolAsync(DesignerCaller(callerTenant), request, ct);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BlueprintDbContext_EnforcesBlueprintSchema_ForcedRlsOnAuditAndDomainTables_AndGxpConventions()
    {
        DbContextOptions<BlueprintDbContext> options = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql("Host=localhost;Database=cadence_blueprint_model_test")
            .Options;

        using var context = new BlueprintDbContext(options);
        context.SchemaName.Should().Be("blueprint");

        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string sql = string.Join(
            Environment.NewLine,
            migrations.Migrations.Values
                .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
                .Select(op => op.Sql));

        foreach (string table in new[]
        {
            "audit_log_entries",
            "blueprint_protocol_builds",
            "blueprint_amendment_impacts",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("blueprint", table));
        }

        foreach (Type entityType in new[]
        {
            typeof(BlueprintProtocolBuild),
            typeof(BlueprintAmendmentImpact),
        })
        {
            typeof(IGxPAuditable).IsAssignableFrom(entityType).Should().BeTrue();
            var efEntity = context.Model.FindEntityType(entityType);
            efEntity.Should().NotBeNull();
            efEntity!.GetSchema().Should().Be("blueprint");
            efEntity.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
            efEntity.FindProperty(nameof(IGxPAuditable.VersionIndex))!.IsConcurrencyToken.Should().BeTrue();
        }
    }
}
