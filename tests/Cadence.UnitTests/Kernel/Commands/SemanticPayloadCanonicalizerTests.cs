using System;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Protocol;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel.Commands;

/// <summary>
/// Unit verification for <c>CORE-FEAT-704</c> (<see cref="SemanticPayloadCanonicalizer"/> and
/// <see cref="IdempotencyScopeResolver"/>): NFC Unicode normalization, decimal equivalence, omission vs explicit null,
/// ordered sequence sensitivity, object key invariance, and transport metadata exclusion.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SemanticPayloadCanonicalizerTests
{
    private readonly SemanticPayloadCanonicalizer _canonicalizer = new();

    [Fact(DisplayName = "Canonicalizer_NormalizesUnicodeNfc_AndIgnoresTransportMetadata")]
    public void NormalizesUnicodeNfcAndIgnoresTransportMetadata()
    {
        var tenant = TenantId.New();
        var study = StudyId.New();
        var sponsor = OrganizationId.New();
        var version = ProtocolVersionId.New();

        // NFD decomposed "E\u0301" vs NFC composed "\u00C9"
        var nfdTitle = "E\u0301tude Clinique";
        var nfcTitle = "\u00C9tude Clinique";

        var cmd1 = new RegisterStudyWithInitialProtocol(
            tenant,
            study,
            sponsor,
            version,
            "STUDY-NFC",
            nfdTitle,
            "Phase 2",
            """{"title":"Demo","epochs":[{"id":"E1","name":"Screening","order":1}],"activities":[],"collections":[]}""",
            IdempotencyKey: "key-1",
            ReasonForChange: "Initial registration");

        var cmd2 = new RegisterStudyWithInitialProtocol(
            tenant,
            study,
            sponsor,
            version,
            "STUDY-NFC",
            nfcTitle,
            "Phase 2",
            """{"collections":[],"activities":[],"epochs":[{"order":1,"name":"Screening","id":"E1"}],"title":"Demo"}""",
            IdempotencyKey: "key-2-different-transport-key",
            ReasonForChange: "Initial registration");

        var hash1 = _canonicalizer.ComputeDigest(cmd1, typeof(RegisterStudyWithInitialProtocol));
        var hash2 = _canonicalizer.ComputeDigest(cmd2, typeof(RegisterStudyWithInitialProtocol));

        hash1.Should().Be(hash2, "NFC-equivalent strings, reordered JSON object keys, and distinct idempotency keys must produce identical semantic payload hashes");
    }

    [Fact(DisplayName = "Canonicalizer_NormalizesDecimals_AndPreservesArrayOrder")]
    public void NormalizesDecimalsAndPreservesArrayOrder()
    {
        var tenant = TenantId.New();
        var parent = ProtocolVersionId.New();
        var child = ProtocolVersionId.New();

        var amendment1 = new ProtocolAmendment(
            "Adjust dosing",
            "PK review",
            AmendmentClassification.Substantial,
            "Updated dose",
            ["ELM-1", "ELM-2"],
            TransitionPolicy.RequiresReconsent);

        var amendment2 = new ProtocolAmendment(
            "Adjust dosing",
            "PK review",
            AmendmentClassification.Substantial,
            "Updated dose",
            ["ELM-2", "ELM-1"],
            TransitionPolicy.RequiresReconsent);

        var cmdDecimalA = new ForkProtocolVersion(
            tenant,
            parent,
            child,
            amendment1,
            "key-a",
            "Amend",
            Content: """{"dose":1.00,"offset":-0.0,"window":2.500}""");

        var cmdDecimalB = new ForkProtocolVersion(
            tenant,
            parent,
            child,
            amendment1,
            "key-a",
            "Amend",
            Content: """{"window":2.5,"offset":0,"dose":1}""");

        var cmdReorderedArray = new ForkProtocolVersion(
            tenant,
            parent,
            child,
            amendment2,
            "key-a",
            "Amend",
            Content: """{"dose":1,"offset":0,"window":2.5}""");

        _canonicalizer.ComputeDigest(cmdDecimalA, typeof(ForkProtocolVersion))
            .Should().Be(_canonicalizer.ComputeDigest(cmdDecimalB, typeof(ForkProtocolVersion)));
        _canonicalizer.ComputeDigest(cmdDecimalA, typeof(ForkProtocolVersion))
            .Should().NotBe(_canonicalizer.ComputeDigest(cmdReorderedArray, typeof(ForkProtocolVersion)));
    }

    [Fact(DisplayName = "Canonicalizer_DistinguishesOmittedField_FromExplicitNull")]
    public void DistinguishesOmittedFieldFromExplicitNull()
    {
        var tenant = TenantId.New();
        var study = StudyId.New();
        var sponsor = OrganizationId.New();
        var version = ProtocolVersionId.New();

        var omitted = new RegisterStudyWithInitialProtocol(
            tenant,
            study,
            sponsor,
            version,
            "STUDY-NULL",
            "Null Semantics Study",
            "Phase 1",
            """{"title":"Demo"}""",
            "key-null",
            "Register",
            ReasonDetail: null,
            HasReasonDetail: false);

        var explicitNull = new RegisterStudyWithInitialProtocol(
            tenant,
            study,
            sponsor,
            version,
            "STUDY-NULL",
            "Null Semantics Study",
            "Phase 1",
            """{"title":"Demo"}""",
            "key-null",
            "Register",
            ReasonDetail: null,
            HasReasonDetail: true);

        _canonicalizer.ComputeDigest(omitted, typeof(RegisterStudyWithInitialProtocol)).Should().NotBe(
            _canonicalizer.ComputeDigest(explicitNull, typeof(RegisterStudyWithInitialProtocol)),
            "omitting an optional field is semantically distinct from explicitly supplying null (CORE-FEAT-704)");
    }

    [Fact(DisplayName = "IdempotencyScopeResolver_ScopesBySponsorStudyDelegatedClientAndCommandType")]
    public void ScopeResolverBuildsFullCompositeScope()
    {
        var tenant = TenantId.New();
        var sponsor = OrganizationId.New();
        var study = StudyId.New();
        var version = ProtocolVersionId.New();

        var cmd = new RegisterStudyWithInitialProtocol(
            tenant, study, sponsor, version, "S-1", "Study 1", "Phase 1", "{}", "idem-1", "Reason");
        var metadata = new CommandMetadata(
            CorrelationId: Guid.NewGuid(),
            DelegatedClientId: "client-alpha",
            SponsorId: sponsor,
            StudyId: study);

        var execution = new CommandExecution(
            cmd,
            nameof(RegisterStudyWithInitialProtocol),
            Actor.Person("user-1"),
            DateTimeOffset.UnixEpoch,
            Guid.NewGuid(),
            metadata,
            "digest-1");

        var scope = IdempotencyScopeResolver.Resolve(execution);

        scope.SponsorId.Should().Be(sponsor.Value);
        scope.StudyId.Should().Be(study.Value);
        scope.DelegatedClientId.Should().Be("client-alpha");
        scope.CommandType.Should().Be(nameof(RegisterStudyWithInitialProtocol));
    }
}
