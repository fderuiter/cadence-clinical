using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <content>
/// What the compiled forms promise is also enforced where values are recorded (CAD-3358): each scenario compiles an
/// unmodified fixture through <c>POST /api/v1/blueprint/compilations</c>, promotes and approves it, and records values.
/// </content>
public sealed partial class BlueprintTerminologyLifecyclePostgresTests
{
    private static readonly XNamespace XForms = "http://www.w3.org/2002/xforms";

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-FACT-3")]
    public async Task Scenario18_Scope1CompiledForms_ListSexChoicesAndRequiredFlags_AndCaptureRefusesEmptyRequiredAndUnlistedSex()
    {
        database.SkipIfUnavailable();
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(database.AdminDatabaseConnectionString!, appConnection, Ct);
        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s18");
        CodeSystemVersionId sdtm = await SeedSexCodelistAsync(host, tenantId, "s18");

        var (compiled, design, enrollmentId, collectedAt) = await CompileApproveAndEnrollAsync(host, tenantId, studyId, "s18", "cdisc_usdm4_full_1.json");

        var form = XDocument.Parse(compiled.OpenRosaXml!);
        form.Descendants(XForms + "group").Select(g => g.Attribute("ref")!.Value).Should().Equal("/data/Activity_1", "/data/Activity_3", "/data/Activity_4");
        form.Descendants(XForms + "bind").Should().HaveCount(7).And.OnlyContain(b => b.Attribute("required")!.Value == "true()");
        form.Descendants(XForms + "select1").Should().ContainSingle().Which.Elements(XForms + "item")
            .Select(i => (i.Element(XForms + "value")!.Value, i.Element(XForms + "label")!.Value))
            .Should().Equal(("C16576", "Female"), ("C20197", "Male"));

        CollectionSpec demographics = design.CollectionSpecs.Single(s => s.Id == "Activity_1");
        CollectionInstanceId formId = await OpenFormAsync(host, tenantId, enrollmentId, demographics.Id, collectedAt, "s18");
        const string sex = "Activity_1.BiomedicalConcept_2";
        const string race = "Activity_1.BiomedicalConcept_3";

        Task<CommandResult<CollectedValuesState>> RecordAsync(string itemId, ObservationValue value) =>
            RecordValueAsync(host, tenantId, enrollmentId, formId, itemId, value, collectedAt, "s18");

        // An empty value is refused, and so is a Sex code that the form does not offer.
        ShouldRefuse(await RecordAsync(race, new TextValue(string.Empty)), race, "text");
        ShouldRefuse(await RecordAsync(sex, new CodedValue(sdtm, "C17998")), sex, "C17998");

        // The form saves with one required item filled, and cannot be signed while the others are empty.
        CommandResult<CollectedValuesState> saved = await RecordAsync(sex, new CodedValue(sdtm, "C20197"));
        saved.IsSuccess.Should().BeTrue(saved.Error?.Message);
        string hash = CollectionInstance.ContentHashOf(saved.Value!.Values.Select(v => new CollectionContentEntry(v.ObservationId, v.Revision, v.Value)));
        CommandResult<AttestationId> signed = await SendKernelAsync(host, "exec-s18", new SignCollectionInstance(
            tenantId, AttestationId.New(), formId, enrollmentId, AttestationMeaning.Approved, hash,
            host.Services.GetRequiredService<IClock>().UtcNow, "pwd+otp", $"sign-{Guid.NewGuid():N}", "Attempt to sign an incomplete form"));
        signed.IsSuccess.Should().BeFalse("three required items are empty");
        signed.Error!.Code.Should().Be(CollectionErrors.NotReadyToSign.Code);
        signed.Error.Message.Should().Contain(race);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-FACT-3")]
    public async Task Scenario19_Arc01CompiledForms_AskForAWholeNumber_AndCaptureRefusesAFraction()
    {
        database.SkipIfUnavailable();
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(database.AdminDatabaseConnectionString!, appConnection, Ct);
        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s19");

        var (compiled, design, enrollmentId, collectedAt) = await CompileApproveAndEnrollAsync(host, tenantId, studyId, "s19", Path.Combine("arc01", "ARC-01-v2.json"));

        const string signal = "OBS.BC_SIGNAL";
        XDocument.Parse(compiled.OpenRosaXml!).Descendants(XForms + "bind").Single(b => b.Attribute("type")!.Value == "integer")
            .Attribute("nodeset")!.Value.Should().Be("/data/OBS/OBS_2eBC_SIGNAL");
        design.CollectionSpecs.SelectMany(s => s.Items).Single(i => i.Id == signal).Format.Should().Be(ItemValueFormat.WholeNumber);

        CollectionInstanceId formId = await OpenFormAsync(host, tenantId, enrollmentId, "OBS", collectedAt, "s19");
        ObservationId observation = ObservationId.New();

        ShouldRefuse(
            await RecordValueAsync(host, tenantId, enrollmentId, formId, signal, new QuantityValue(82.5m, "1"), collectedAt, "s19"),
            signal,
            "takes a whole number, not 82.5");

        CommandResult<CollectedValuesState> saved = await RecordValueAsync(
            host, tenantId, enrollmentId, formId, signal, new QuantityValue(82m, "1"), collectedAt, "s19", observation);
        saved.IsSuccess.Should().BeTrue(saved.Error?.Message);

        // A correction is held to the same limit.
        CommandResult<ObservationState> corrected = await SendKernelAsync(host, "exec-s19", new CorrectObservation(
            tenantId, observation, enrollmentId, new QuantityValue(82.5m, "1"), 1, $"corr-{Guid.NewGuid():N}", "Attempt to correct to a fraction"));
        corrected.IsSuccess.Should().BeFalse();
        corrected.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
    }

    /// <summary>
    /// ARC-01's edit checks name items as <c>form.field</c> (CAD-3265). Every name resolves in the approved design that
    /// Blueprint compiled, and the checks fire on values read back from the forms captured against it.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task Scenario21_Arc01EditChecks_ResolveTheirItemsInTheCompiledDesign_AndFireOnCapturedValues()
    {
        database.SkipIfUnavailable();
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(database.AdminDatabaseConnectionString!, appConnection, Ct);
        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s21");
        var (_, design, enrollmentId, collectedAt) = await CompileApproveAndEnrollAsync(host, tenantId, studyId, "s21", Path.Combine("arc01", "ARC-01-v2.json"));

        using var json = JsonDocument.Parse(await ReadFixtureAsync(Path.Combine("arc01", "arc01-edit-checks.rulepack.json")));
        var (pack, problems) = RulePackJson.Read(json.RootElement);
        problems.Should().BeEmpty();
        Dictionary<string, string> formOfItem = design.CollectionSpecs.SelectMany(s => s.Items.Select(i => (i.Id, Form: s.Id))).ToDictionary(x => x.Id, x => x.Form);
        pack!.Rules.Should().HaveCount(7);
        foreach (var rule in pack.Rules)
        {
            design.CollectionSpecs.Should().Contain(s => s.Id == rule.Applicability.Dataset, rule.Id);
            foreach (string name in RuleExpressionJson.Variables(rule.Condition).Append(rule.Applicability.Variable!))
            {
                formOfItem.Should().ContainKey(name, rule.Id).WhoseValue.Should().Be(name.Split('.')[0], rule.Id);
            }
        }

        CollectionInstanceId formId = await OpenFormAsync(host, tenantId, enrollmentId, "OBS", collectedAt, "s21");
        async Task RecordAsync(string itemId, ObservationValue value)
        {
            CommandResult<CollectedValuesState> saved = await RecordValueAsync(host, tenantId, enrollmentId, formId, itemId, value, collectedAt, "s21");
            saved.IsSuccess.Should().BeTrue(saved.Error?.Message);
        }

        async Task<string[]> FiredAsync()
        {
            using IServiceScope scope = host.Services.CreateScope();
            CollectionInstanceRecord form = (await scope.ServiceProvider.GetRequiredService<ICollectionInstanceRecords>().FindAsync(tenantId, formId, Ct))!;
            return [.. new DotNetRuleEvaluator()
                .Evaluate(
                    pack,
                    new RuleEvaluationContext(ValidationStage.Collection, new DateOnly(2027, 1, 30)),
                    [CollectionValidationService.BuildRuleRecord(form, [form], draftOverlay: null)])
                .Select(v => v.RuleId)];
        }

        CodedValue Choice(string itemId, string code) =>
            new(design.CollectionSpecs.SelectMany(s => s.Items).Single(i => i.Id == itemId).Terminology!.CodeSystemVersionId, code);

        (await FiredAsync()).Should().Equal(["EC01"], "the signal score is empty");
        await RecordAsync("OBS.BC_SIGNAL", new QuantityValue(101m, "1"));
        (await FiredAsync()).Should().Equal(["EC01"], "101 is above 100");
        await RecordAsync("OBS.BC_MODE", Choice("OBS.BC_MODE", "MANUAL"));
        await RecordAsync("OBS.BC_QUALITY", Choice("OBS.BC_QUALITY", "REPEAT"));
        (await FiredAsync()).Should().Equal("EC01", "EC02", "EC05");
        await RecordAsync("OBS.BC_REASON", new TextValue("Automatic reading failed"));
        (await FiredAsync()).Should().Equal("EC01", "EC05");
    }

    /// <summary>
    /// A design promoted before items had a format (CAD-3358) and the same source compiled again: the repeat build is
    /// accepted and repeatable (CAD-3266), and reaches the study only as an amended version. The approved one is unchanged.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task Scenario20_Arc01RebuiltAfterItemFormats_IsANewVersionOfAnApprovedProtocol_NotAConflict()
    {
        database.SkipIfUnavailable();
        string appConnection = database.ConnectionString!;
        string adminConnection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(adminConnection, appConnection, Ct);
        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s20");
        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "lead-s20", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);
        string payload = await ReadFixtureAsync(Path.Combine("arc01", "ARC-01-v2.json"));
        Task<BlueprintCompilationArtifact> BuildAsync() => CompileAsync(client, clinicalTenant, clinicalStudy, "v1.1", payload, "usdm_json", "ARC-01-v2.json");

        // The approved version holds the design as an earlier release imported it, with no item formats.
        BlueprintCompilationArtifact first = await BuildAsync();
        ProtocolVersionId approved = ProtocolVersionId.FromGuid(
            (await PromoteAsync(host, client, lead, clinicalTenant, first.BuildId, "Promote the first build")).KernelProtocolVersionId);
        ProtocolDesign current = ProtocolDesignDocument.Read(await ReadProtocolVersionContentAsync(adminConnection, approved.Value)).Design!;
        ProtocolDesign earlier = current with
        {
            CollectionSpecs = [.. current.CollectionSpecs.Select(s => s with { Items = [.. s.Items.Select(i => i with { Format = null })] })],
        };
        string earlierContent = ProtocolDesignDocument.Write(earlier);
        earlierContent.Should().NotContain("\"format\"");
        await OkAsync(host, "s20", new ReviseProtocolDraft(tenantId, approved, earlierContent, Amendment: null, "rev-s20", "Hold the design of an earlier release"));
        await ApproveAsync(host, tenantId, "s20", approved);
        string approvedContent = await ReadProtocolVersionContentAsync(adminConnection, approved.Value);

        // The repeat build is a build of its own with the same outputs.
        BlueprintCompilationArtifact repeat = await BuildAsync();
        repeat.BuildId.Should().NotBe(first.BuildId);
        repeat.BuildFingerprint.Should().Be(first.BuildFingerprint);
        repeat.CanonicalUsdmSha256.Should().Be(first.CanonicalUsdmSha256);
        repeat.CompiledFormHash.Should().Be(first.CompiledFormHash);

        // It is not a second first version, whatever its content hash.
        HttpResponseMessage asFirst = await SendPromoteRequestAsync(host, client, lead, clinicalTenant, repeat.BuildId, "Promote the repeat build as a first version");
        asFirst.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await asFirst.Content.ReadAsStringAsync(Ct)).Should().Contain(ProtocolErrors.FirstVersionExists.Code);

        // As an amendment of the approved version it is accepted.
        HttpResponseMessage asAmendment = await SendPromoteRequestAsync(
            host, client, lead, clinicalTenant, repeat.BuildId, "Promote the repeat build as an amendment",
            new BlueprintPromotionRequest(
                clinicalTenant,
                BlueprintPromotionMode.ForkApproved,
                "Carry item formats",
                ParentKernelProtocolVersionId: approved.Value,
                Amendment: new BlueprintPromotionAmendment(
                    "Carry item formats", "Whole numbers and dates are now stated", BlueprintAmendmentClassification.NonSubstantial,
                    "States the format of whole-number and date items", ["OBS"], BlueprintTransitionPolicy.NewParticipantsOnly)));
        string body = await asAmendment.Content.ReadAsStringAsync(Ct);
        asAmendment.StatusCode.Should().Be(HttpStatusCode.OK, body);
        BlueprintPromotionResult amended = JsonSerializer.Deserialize<BlueprintPromotionResult>(body, SnakeCaseJson)!;
        amended.KernelProtocolVersionNumber.Should().Be(2);
        amended.KernelStatus.Should().Be(nameof(ProtocolVersionStatus.Draft));

        (await ReadProtocolVersionContentAsync(adminConnection, approved.Value)).Should().Be(approvedContent);
        ProtocolDesignDocument.Read(await ReadProtocolVersionContentAsync(adminConnection, amended.KernelProtocolVersionId)).Design!
            .CollectionSpecs.SelectMany(s => s.Items).Count(i => i.Format is not null).Should().Be(6, "one whole number and five dates");
    }

    private static void ShouldRefuse(CommandResult<CollectedValuesState> result, string itemId, string reason)
    {
        result.IsSuccess.Should().BeFalse($"{itemId} must refuse the value");
        result.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        result.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);
        result.Error.Errors![itemId].Should().ContainSingle().Which.Should().ContainEquivalentOf(reason);
    }

    private static Task<CommandResult<CollectedValuesState>> RecordValueAsync(
        SingleProductTestHost host,
        TenantId tenantId,
        EnrollmentId enrollmentId,
        CollectionInstanceId formId,
        string itemId,
        ObservationValue value,
        DateTimeOffset collectedAt,
        string tag,
        ObservationId? observation = null) =>
        SendKernelAsync(host, $"exec-{tag}", new RecordCollectedValues(
            tenantId, formId, enrollmentId,
            [new CollectedValue(itemId, value, 0, observation ?? ObservationId.New(), collectedAt)],
            $"rec-{Guid.NewGuid():N}", "Record a value on the compiled form"));

    private static async Task<CollectionInstanceId> OpenFormAsync(
        SingleProductTestHost host, TenantId tenantId, EnrollmentId enrollmentId, string specId, DateTimeOffset collectedAt, string tag)
    {
        CollectionInstanceId formId = CollectionInstanceId.New();
        await OkAsync(host, tag, new OpenCollectionInstance(tenantId, formId, enrollmentId, specId, PlannedActivityId: null, collectedAt, $"open-{formId.Value:N}", "Open the form"));
        return formId;
    }

    private static async Task<CodeSystemVersionId> SeedSexCodelistAsync(SingleProductTestHost host, TenantId tenantId, string tag)
    {
        CodeSystemId system = CodeSystemId.New();
        CodeSystemVersionId version = CodeSystemVersionId.New();
        await OkAsync(host, tag, new RegisterCodeSystem(
            tenantId, system, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-{system.Value:N}", "Seed SDTM CT"));
        await OkAsync(host, tag, new ImportCodeSystemVersion(
            tenantId,
            version,
            system,
            "2024-09-27",
            new DateOnly(2024, 9, 27),
            new TerminologyPackage(new string('6', 64), "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 512, "application/json"),
            [
                new CodeSystemEntryData("C16576", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                new CodeSystemEntryData("C17998", "Unknown", GroupCode: "C66731", SubmissionValue: "U"),
                new CodeSystemEntryData("C20197", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                new CodeSystemEntryData("C45908", "Intersex", GroupCode: "C66731", SubmissionValue: "INTERSEX"),
            ],
            $"imp-{version.Value:N}",
            "Seed SDTM CT 2024-09-27 with C66731"));
        return version;
    }

    /// <summary>Compiles a fixture over HTTP, promotes it, approves it, makes it effective and enrolls one participant.</summary>
    private async Task<(BlueprintCompilationArtifact Compiled, ProtocolDesign Design, EnrollmentId Enrollment, DateTimeOffset CollectedAt)> CompileApproveAndEnrollAsync(
        SingleProductTestHost host, TenantId tenantId, StudyId studyId, string tag, string fixture)
    {
        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, $"lead-{tag}", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);
        BlueprintCompilationArtifact compiled = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", await ReadFixtureAsync(fixture), "usdm_json", Path.GetFileName(fixture));
        BlueprintPromotionResult promoted = await PromoteAsync(host, client, lead, clinicalTenant, compiled.BuildId, "Promote the compiled fixture");
        ProtocolVersionId version = ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId);

        await ApproveAsync(host, tenantId, tag, version);

        // Approval compiles the design again with the registered codelists. It stores the forms the build showed.
        (await ReadFormHashAsync(database.AdminDatabaseConnectionString!, version)).Should().Be(compiled.CompiledFormHash);

        IClock clock = host.Services.GetRequiredService<IClock>();
        ArtifactState ethics = await OkAsync(host, tag, new RegisterArtifact(
            tenantId, ArtifactId.New(), ArtifactVersionId.New(), ArtifactKind.EthicsApproval, studyId, "IRB Approval",
            new ArtifactContent(ContentHash.OfBytes("irb"u8), 64, "application/pdf", $"s3://etmf/irb-{tag}.pdf"), $"irb-{version.Value:N}", "Register the IRB approval"));
        DateTimeOffset effectiveAt = clock.UtcNow.AddMinutes(-10);
        EffectivityId effectivity = EffectivityId.New();
        await OkAsync(host, tag, new DeclareEffectivity(tenantId, effectivity, version, EffectivityScope.Study(), effectiveAt, $"deff-{version.Value:N}", "Declare effectivity"));
        await OkAsync(host, tag, new ChangeEffectivityStatus(
            tenantId, effectivity, EffectivityStatus.Effective, effectiveAt.AddMinutes(1), [ethics.LatestVersionId], $"ceff-{version.Value:N}", "Activate effectivity"));

        OrganizationId institution = OrganizationId.New();
        SiteId site = SiteId.New();
        StudySiteId studySite = StudySiteId.New();
        await OkAsync(host, tag, new RegisterOrganization(tenantId, institution, $"INST-{tag}", "Medical Center", OrganizationKind.SiteInstitution, $"inst-{institution.Value:N}", "Register the institution"));
        await OkAsync(host, tag, new RegisterSite(tenantId, site, institution, $"SITE-{tag}", "Site", "US", $"site-{site.Value:N}", "Register the site"));
        await OkAsync(host, tag, new LinkSiteToStudy(tenantId, studySite, studyId, site, $"link-{studySite.Value:N}", "Link the site"));
        await OkAsync(host, tag, new ActivateStudySite(tenantId, studySite, $"act-{studySite.Value:N}", "Activate the site"));

        ParticipantId participant = ParticipantId.New();
        EnrollmentId enrollment = EnrollmentId.New();
        DateTimeOffset collectedAt = clock.UtcNow.AddMinutes(-1);
        await OkAsync(host, tag, new RegisterParticipant(tenantId, participant, $"part-{participant.Value:N}", "Register the participant"));
        await OkAsync(host, tag, new ScreenParticipant(
            tenantId, enrollment, participant, studySite, SubjectCode.From($"{tag.ToUpperInvariant()}-001"), collectedAt.AddMinutes(-1), $"scr-{enrollment.Value:N}", "Screen the participant"));
        await OkAsync(host, tag, new ChangeEnrollmentStatus(tenantId, enrollment, EnrollmentStatus.Enrolled, collectedAt, $"enr-{enrollment.Value:N}", "Enroll the participant"));

        string content = await ReadProtocolVersionContentAsync(database.AdminDatabaseConnectionString!, version.Value);
        return (compiled, ProtocolDesignDocument.Read(content).Design!, enrollment, collectedAt);
    }

    private static Task<string> ReadFixtureAsync(string fixture) => File.ReadAllTextAsync(
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", fixture)), Ct);

    private static async Task<string?> ReadFormHashAsync(string connection, ProtocolVersionId version)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand("SELECT form_hash FROM kernel.form_version_snapshots WHERE protocol_version_id = @id", conn);
        cmd.Parameters.AddWithValue("id", version.Value);
        return (string?)await cmd.ExecuteScalarAsync(Ct);
    }

    private static async Task ApproveAsync(SingleProductTestHost host, TenantId tenantId, string tag, ProtocolVersionId version)
    {
        ProtocolVersionState submitted = await OkAsync(host, tag, new SubmitProtocolVersionForReview(tenantId, version, $"sub-{version.Value:N}", "Submit the protocol"));
        AttestationId approval = AttestationId.New();
        await OkAsync(host, tag, new Attest(
            tenantId, approval, AttestationMeaning.Approved,
            new AttestationTarget(AttestationTarget.ProtocolVersionKind, version.Value, submitted.ContentHash!),
            host.Services.GetRequiredService<IClock>().UtcNow.AddMinutes(-1), "pwd+otp", $"att-{version.Value:N}", "Attest the approval"));
        await OkAsync(host, tag, new ApproveProtocolVersion(tenantId, version, approval, $"app-{version.Value:N}", "Approve the protocol"));
    }

    private static async Task<TResult> OkAsync<TResult>(SingleProductTestHost host, string tag, ICommand<TResult> command)
    {
        CommandResult<TResult> result = await SendKernelAsync(host, $"exec-{tag}", command);
        result.IsSuccess.Should().BeTrue($"{command.GetType().Name}: {result.Error?.Message}");
        return result.Value!;
    }
}
