using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormProjectionDedupeTests
{
    [Fact(DisplayName = "ConsumersAndValidation_UseStudyIdRuleInputsAndBatchedHeadersWithoutFullFindAsync")]
    public async Task ConsumersAndValidationUseStudyIdRuleInputsAndBatchedHeadersWithoutFullFindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var studyId = StudyId.New();
        var siteId = StudySiteId.New();
        var enrollmentId = EnrollmentId.New();
        var formId = CollectionInstanceId.New();
        var obsId = ObservationId.New();
        var item = new CollectionItem("sbp", ConceptRef.New(), "mm[Hg]", Required: true);

        // 1. CollectionValidationService.PreviewFormAsync calls ListRuleInputsForEnrollmentAsync (0 ListRecordsForEnrollmentAsync calls).
        var packId = LibraryItemId.New();
        var rulePack = new RulePack(
            RuleAuthority.Sponsor,
            "Vitals Rules",
            [
                new Rule(
                    "R_SBP_HIGH",
                    1,
                    RuleAuthority.Sponsor,
                    new SourceCitation("Sponsor Edit Checks", "1.1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, "cs.vitals", "sbp"),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(
                        ComparisonOperator.Greater,
                        new VariableExpression("sbp"),
                        new LiteralExpression(RuleValue.FromNumber(180m))),
                    "SBP exceeds 180",
                    null,
                    EffectivePeriod.Always),
            ]);
        var packView = new LibraryItemView(
            packId,
            LibraryItemKind.RulePack,
            "vitals.pack",
            1,
            "Vitals Rules",
            RulePackJson.ToJson(rulePack),
            "hash-1",
            GovernanceStatus.Approved,
            [],
            AttestationId.New(),
            null);
        var standards = Substitute.For<IStandardsRegistry>();
        standards.FindStudyStandardsAsync(tenant, studyId, Arg.Any<CancellationToken>())
            .Returns(new StudyStandardsProfileView(StudyStandardsProfileId.New(), studyId, 1, [], [], [packId]));
        standards.FindLibraryItemAsync(tenant, packId, Arg.Any<CancellationToken>())
            .Returns(packView);
        standards.FindLibraryItemsAsync(tenant, Arg.Any<IReadOnlyCollection<LibraryItemId>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<LibraryItemId, LibraryItemView> { [packId] = packView });
        standards.FindLibraryItemHeadersAsync(tenant, Arg.Any<IReadOnlyCollection<LibraryItemId>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<LibraryItemId, LibraryItemHeader> { [packId] = LibraryItemHeader.FromView(packView) });

        var ruleInput = new CollectionRuleInput(
            formId,
            enrollmentId,
            studyId,
            ProtocolVersionId.New(),
            "cs.vitals",
            At,
            [item],
            [new CollectionRuleValue("sbp", obsId, new QuantityValue(120m, "mm[Hg]"))],
            "Vital signs");
        var targetRecord = new CollectionInstanceRecord(
            formId, enrollmentId, ParticipantId.New(), studyId, siteId, ruleInput.ProtocolVersionId,
            "cs.vitals", "act.week12", At, "crc", At, 1, [item], [], [], [], [], null, "Vital signs");

        var ruleForms = new CountingCollectionInstanceRecords(
            ruleInputs: [ruleInput],
            throwOnListRecords: true,
            throwOnFind: true);
        var validationService = new CollectionValidationService(
            new RulePackLoader(standards),
            standards,
            new DotNetRuleEvaluator(),
            ruleForms,
            Substitute.For<IValidationFindings>());

        var draft = new Dictionary<string, ObservationValue?>(StringComparer.Ordinal)
        {
            ["sbp"] = new QuantityValue(195m, "mm[Hg]"),
        };
        var unblindedWarnings = await validationService.PreviewFormAsync(
            tenant, targetRecord, draft, new DateOnly(2026, 4, 10), unblinded: true, ct);
        var blindedWarnings = await validationService.PreviewFormAsync(
            tenant, targetRecord, draft, new DateOnly(2026, 4, 10), unblinded: false, ct);
        unblindedWarnings.Should().ContainSingle(w => w.RuleId == "R_SBP_HIGH" && w.ItemId == "sbp");
        blindedWarnings.Should().BeEquivalentTo(unblindedWarnings);
        ruleForms.ListRuleInputsCalls.Should().Be(2);
        ruleForms.ListRecordsCalls.Should().Be(0);

        // 2. EvaluateEditChecksOnCollectionChanged uses ObservationRecord.StudyId directly on ObservationCorrected (0 FindAsync calls).
        await using var sqlite = await SqliteExecutionContextFactory.CreateAsync(ct);
        var obsReader = Substitute.For<IObservationRecords>();
        obsReader.FindAsync(tenant, obsId, Arg.Any<CancellationToken>())
            .Returns(new ObservationRecord(
                obsId,
                enrollmentId,
                ParticipantId.New(),
                studyId,
                item.Concept,
                new QuantityValue(195m, "mm[Hg]"),
                At,
                2,
                [],
                [],
                [],
                [],
                CollectionInstanceId: formId,
                ItemId: "sbp"));
        var stubValidation = Substitute.For<ICollectionValidationService>();
        StudyId? validatedStudy = null;
        stubValidation.ValidateStudyCollectionsAsync(
                tenant,
                Arg.Do<StudyId>(s => validatedStudy = s),
                Arg.Any<DateOnly>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<CommandMetadata?>(),
                Arg.Any<CancellationToken>())
            .Returns(CommandResult<CollectionValidationResult>.Success(
                new CollectionValidationResult(null, [])));

        var consumer = new EvaluateEditChecksOnCollectionChanged(
            stubValidation,
            ruleForms,
            obsReader,
            Substitute.For<IValidationFindings>(),
            sqlite,
            Substitute.For<IKernelCommandSender>());

        var correctedAttr = typeof(ObservationCorrected).GetCustomAttribute<KernelEventAttribute>()!;
        var correctedPayload = JsonSerializer.SerializeToElement(
            new ObservationCorrected(
                tenant, obsId, enrollmentId, 2, 1, new QuantityValue(195m, "mm[Hg]"), "Corrected"),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var envelope = new EventEnvelope(
            Guid.CreateVersion7(),
            correctedAttr.Type,
            correctedAttr.SchemaVersion,
            tenant,
            null,
            At,
            "crc@example.test",
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            null,
            correctedPayload);
        await consumer.ConsumeAsync(new KernelEventDelivery("edit-check-probe", envelope), ct);
        validatedStudy.Should().Be(studyId, "consumer reads StudyId directly from ObservationRecord without calling forms.FindAsync");
        ruleForms.FindCalls.Should().Be(0);

        // 3. FormQueryEscalationService batches FindHeadersAsync + ResolveManyAsync when an enrollment lacks site metadata.
        var overdueOpenAt = At.AddDays(-15);
        await using (var db = sqlite.Create(tenant))
        {
            var (overdue, _) = FormQuery.Raise(
                FormQueryId.New(), tenant, formId, enrollmentId, "sbp", obsId, 1,
                "Overdue query", AssertionId.New(), "cra", overdueOpenAt, "SDV");
            overdue.Escalate("cra", overdueOpenAt.AddDays(14), "14-day SLA");
            db.FormQueries.Add(overdue);
            using (db.PermitCommandWrites())
            {
                await db.SaveChangesAsync(ct);
            }
        }

        var escalationForms = new CountingCollectionInstanceRecords(
            headers: new Dictionary<CollectionInstanceId, CollectionInstanceHeader>
            {
                [formId] = new CollectionInstanceHeader(
                    formId, enrollmentId, ParticipantId.New(), studyId, siteId, ProtocolVersionId.New(), "cs.vitals", "act.week12", At, At, 1),
            },
            throwOnFind: true);
        var unassignedNavigator = new CountingNavigator(
            studyId,
            siteId,
            enrollmentId,
            siteCode: "017",
            subjectCode: "017-0001",
            directEnrollmentUnderStudy: true);
        var digestSender = new DigestCommandSender();
        var escalation = new FormQueryEscalationService(
            new FakeClock(At),
            escalationForms,
            unassignedNavigator,
            sqlite,
            digestSender);

        var pass = await escalation.RunStudyPassAsync(tenant, studyId, "SLA pass", ct);
        pass.IsSuccess.Should().BeTrue();
        pass.Value!.Digests.Should().NotBeEmpty();
        escalationForms.FindHeadersCalls.Should().Be(1);
        escalationForms.FindCalls.Should().Be(0);
        unassignedNavigator.GetStudyEnrollmentsCalls.Should().Be(1);
        unassignedNavigator.GetChildrenCalls.Should().Be(0);
        unassignedNavigator.ResolveManyCalls.Should().Be(1);

        // 4. Multi-site escalation pass maps all study enrollments in one GetStudyEnrollmentsAsync call without per-site GetChildrenAsync.
        var multiSiteEnrollments = Enumerable.Range(1, 5)
            .Select(i => new StudyEnrollmentNode(
                EnrollmentId.New(),
                $"0{i}-0001",
                StudySiteId.New(),
                $"0{i}"))
            .ToList();
        await using (var db = sqlite.Create(tenant))
        {
            foreach (var node in multiSiteEnrollments)
            {
                var (q, _) = FormQuery.Raise(
                    FormQueryId.New(), tenant, CollectionInstanceId.New(), node.EnrollmentId, "sbp", ObservationId.New(), 1,
                    "Site overdue query", AssertionId.New(), "cra", overdueOpenAt, "SDV");
                q.Escalate("cra", overdueOpenAt.AddDays(14), "14-day SLA");
                db.FormQueries.Add(q);
            }

            using (db.PermitCommandWrites())
            {
                await db.SaveChangesAsync(ct);
            }
        }

        var multiSiteForms = new CountingCollectionInstanceRecords(throwOnFind: true);
        var multiSiteNavigator = new CountingNavigator(
            studyId,
            siteId,
            enrollmentId,
            siteCode: "017",
            subjectCode: "017-0001",
            extraEnrollments: multiSiteEnrollments);
        var multiSiteEscalation = new FormQueryEscalationService(
            new FakeClock(At),
            multiSiteForms,
            multiSiteNavigator,
            sqlite,
            new DigestCommandSender());
        var multiSitePass = await multiSiteEscalation.RunStudyPassAsync(tenant, studyId, "Multi-site SLA pass", ct);
        multiSitePass.IsSuccess.Should().BeTrue();
        multiSitePass.Value!.Digests.Should().HaveCount(7, "1 study-wide digest + 6 site digests (017 + 01..05)");
        multiSiteNavigator.GetStudyEnrollmentsCalls.Should().Be(1);
        multiSiteNavigator.GetChildrenCalls.Should().Be(0);
        multiSiteForms.FindHeadersCalls.Should().Be(0, "all enrollments already carry site metadata from GetStudyEnrollmentsAsync");
        multiSiteForms.FindCalls.Should().Be(0);

        // 5. EvaluateEditChecksOnCollectionChanged pre-hydrates multi-form findings via a single FindManyAsync call.
        var secondFormId = CollectionInstanceId.New();
        var secondObsId = ObservationId.New();
        var record1 = new CollectionInstanceRecord(
            formId,
            enrollmentId,
            ParticipantId.New(),
            studyId,
            siteId,
            ruleInput.ProtocolVersionId,
            "cs.vitals",
            "act.week12",
            At,
            "crc",
            At,
            1,
            [item],
            [new CollectedValueView("sbp", obsId, item.Concept, new QuantityValue(195m, "mm[Hg]"), At, 1, "crc", At)],
            [],
            [],
            [],
            null,
            "Vital signs");
        var record2 = new CollectionInstanceRecord(
            secondFormId,
            enrollmentId,
            ParticipantId.New(),
            studyId,
            siteId,
            ruleInput.ProtocolVersionId,
            "cs.vitals",
            "act.week16",
            At,
            "crc",
            At,
            1,
            [item],
            [new CollectedValueView("sbp", secondObsId, item.Concept, new QuantityValue(198m, "mm[Hg]"), At, 1, "crc", At)],
            [],
            [],
            [],
            null,
            "Vital signs");
        var multiFormRecords = new CountingCollectionInstanceRecords(
            recordsById: new Dictionary<CollectionInstanceId, CollectionInstanceRecord>
            {
                [formId] = record1,
                [secondFormId] = record2,
            },
            throwOnFind: true);
        var multiFindingValidation = Substitute.For<ICollectionValidationService>();
        var runId = ValidationRunId.New();
        multiFindingValidation
            .ValidateStudyCollectionsAsync(
                tenant,
                studyId,
                Arg.Any<DateOnly>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<CommandMetadata?>(),
                Arg.Any<CancellationToken>())
            .Returns(CommandResult<CollectionValidationResult>.Success(
                new CollectionValidationResult(
                    null,
                    [
                        new ValidationFindingView(
                            ValidationFindingId.New(),
                            studyId,
                            ValidationStage.Collection,
                            "pack.vitals",
                            packId,
                            "R-SBP-1",
                            1,
                            ValidationSeverity.Warning,
                            new FindingTarget(FindingTargetKind.DatasetRecord, "cs.vitals", formId.Value.ToString("D"), "sbp"),
                            "SBP high on form 1",
                            "<= 180",
                            [],
                            null,
                            null,
                            null,
                            FindingStatus.Open,
                            runId,
                            runId,
                            null,
                            null,
                            null,
                            Enrollment: enrollmentId),
                        new ValidationFindingView(
                            ValidationFindingId.New(),
                            studyId,
                            ValidationStage.Collection,
                            "pack.vitals",
                            packId,
                            "R-SBP-2",
                            1,
                            ValidationSeverity.Warning,
                            new FindingTarget(FindingTargetKind.DatasetRecord, "cs.vitals", secondFormId.Value.ToString("D"), "sbp"),
                            "SBP high on form 2",
                            "<= 180",
                            [],
                            null,
                            null,
                            null,
                            FindingStatus.Open,
                            runId,
                            runId,
                            null,
                            null,
                            null,
                            Enrollment: enrollmentId),
                    ])));
        var raisedAutoQueries = new List<RaiseFormQuery>();
        var multiFormSender = Substitute.For<IKernelCommandSender>();
        multiFormSender
            .SendAsync(Arg.Do<RaiseFormQuery>(raisedAutoQueries.Add), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var cmd = ci.ArgAt<RaiseFormQuery>(0);
                var (q, _) = FormQuery.Raise(
                    cmd.QueryId, cmd.TenantId, cmd.FormId, cmd.EnrollmentId, "sbp", cmd.ObservationId, cmd.Revision,
                    cmd.Text, AssertionId.New(), "svc:execution-edit-checks", At, cmd.ReasonForChange, cmd.Origin, cmd.OwnerRole, cmd.Priority);
                return CommandResult<FormQueryState>.Success(FormQueryState.Of(q, 1));
            });
        var multiFormConsumer = new EvaluateEditChecksOnCollectionChanged(
            multiFindingValidation,
            multiFormRecords,
            obsReader,
            Substitute.For<IValidationFindings>(),
            sqlite,
            multiFormSender);
        var savedAttr = typeof(CollectedValuesSaved).GetCustomAttribute<KernelEventAttribute>()!;
        var savedPayload = JsonSerializer.SerializeToElement(
            new CollectedValuesSaved(
                tenant,
                formId,
                enrollmentId,
                studyId,
                ruleInput.ProtocolVersionId,
                "cs.vitals",
                1,
                [new CollectedValueChange("sbp", obsId, 1, null)]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var savedEnvelope = new EventEnvelope(
            Guid.CreateVersion7(),
            savedAttr.Type,
            savedAttr.SchemaVersion,
            tenant,
            null,
            At,
            "crc@example.test",
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            null,
            savedPayload);
        await multiFormConsumer.ConsumeAsync(new KernelEventDelivery("multi-form-edit-check", savedEnvelope), ct);
        raisedAutoQueries.Should().HaveCount(2);
        multiFormRecords.FindManyCalls.Should().Be(1);
        multiFormRecords.FindCalls.Should().Be(0);
    }
}
