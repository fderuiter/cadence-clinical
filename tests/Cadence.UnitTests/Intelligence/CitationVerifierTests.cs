using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Intelligence;

/// <summary>
/// The citation verifier (ADR-2633 §4.6, K-AI-4): a claim or value that does not trace to what the run read is dropped
/// before a person sees it.
/// </summary>
public sealed class CitationVerifierTests
{
    private const string PotassiumJson = """{"type":"quantity","value":6.2,"unit":"mmol/L"}""";

    private readonly IntelligenceWorld world = new();

    [Fact]
    [KernelRule("K-AI-4")]
    public async Task AFabricatedValue_IsDropped_AndTheTrueOneKept()
    {
        var session = await ReadPotassiumAsync();
        var output = Output(
            Claim("Potassium is 6.2 mmol/L, above range.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, PotassiumJson)),
            Claim("Potassium is 7.9 mmol/L, critical.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, """{"type":"quantity","value":7.9,"unit":"mmol/L"}""")));

        var grounded = CitationVerifier.Verify(output, session.ReadSet);

        grounded.Claims.Should().ContainSingle().Which.Text.Should().StartWith("Potassium is 6.2");
        grounded.Dropped.Should().ContainSingle().Which.Should().Match<DroppedItem>(d => d.Index == 1 && d.Reason == DropReason.ValueMismatch);
    }

    [Fact]
    public async Task AValueQuotedInADifferentKeyOrderOrNumberSpelling_StillMatches()
    {
        var session = await ReadPotassiumAsync();
        var output = Output(Claim("Potassium is 6.2 mmol/L.", IntelligenceWorld.Potassium.ToString(),
            Quote(IntelligenceWorld.Potassium, """{ "unit": "mmol/L", "value": 6.20, "type": "quantity" }""")));

        CitationVerifier.Verify(output, session.ReadSet).Claims.Should().ContainSingle();
    }

    [Fact]
    public async Task AValueForAnObjectWhoseValueWasNeverShown_IsDropped()
    {
        var session = await ReadPotassiumAsync();
        await AgentToolTests.CallAsync(session, KernelToolNames.GetNode, new { node = IntelligenceWorld.Site.ToString() });
        var output = Output(Claim("Site 101 enrolled 40.", IntelligenceWorld.Site.ToString(), Quote(IntelligenceWorld.Site, "40")));

        CitationVerifier.Verify(output, session.ReadSet).Dropped.Should().ContainSingle().Which.Reason.Should().Be(DropReason.ValueNotRead);
    }

    [Fact]
    public async Task AValueOfAnUncitedObject_IsDropped()
    {
        var session = await ReadPotassiumAsync();
        var output = Output(new AgentClaim("Potassium is 6.2.", [IntelligenceWorld.Site.ToString()],
            [Quote(IntelligenceWorld.Potassium, PotassiumJson)]));

        CitationVerifier.Verify(output, session.ReadSet).Dropped.Single().Reason.Should().BeOneOf(DropReason.CitationNotRead, DropReason.ValueNotCited);
    }

    [Fact]
    [KernelRule("K-AI-4")]
    public async Task UncitedClaims_AndClaimsCitingWhatWasNotRead_AreDropped()
    {
        var session = await ReadPotassiumAsync();
        var output = Output(
            new AgentClaim("The site is behind on SDV.", []),
            Claim("Sodium is normal.", IntelligenceWorld.Sodium.ToString()),
            Claim("Cites garbage.", "not a ref"),
            Claim("Potassium was recorded.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, PotassiumJson)));

        var grounded = CitationVerifier.Verify(output, session.ReadSet);

        grounded.Claims.Select(c => c.Text).Should().Equal("Potassium was recorded.");
        grounded.Dropped.Select(d => d.Reason).Should().Equal(DropReason.Uncited, DropReason.CitationNotRead, DropReason.CitationInvalid);
    }

    [Fact]
    [KernelRule("K-AI-4")]
    public async Task ACitationPinnedToAnotherVersion_IsNotRead()
    {
        var session = await ReadPotassiumAsync();
        var pinnedToV1 = $"{IntelligenceWorld.Potassium.Kind}:{IntelligenceWorld.Potassium.Id}@1";
        var unpinned = $"{IntelligenceWorld.Potassium.Kind}:{IntelligenceWorld.Potassium.Id}";

        var grounded = CitationVerifier.Verify(
            Output(
                Claim("Old value.", pinnedToV1, Quote(NodeRef.Parse(pinnedToV1), PotassiumJson)),
                Claim("Current value.", unpinned, Quote(IntelligenceWorld.Potassium, PotassiumJson))),
            session.ReadSet);

        IntelligenceWorld.Potassium.Version.Should().Be(2, "the run read version 2");
        grounded.Claims.Select(c => c.Text).Should().Equal("Current value.");
        grounded.Dropped.Single().Reason.Should().Be(DropReason.CitationNotRead);
    }

    [Fact]
    public async Task AffectedObjectsNotRead_AreDropped()
    {
        var session = await ReadPotassiumAsync();
        var output = Output(Claim("Potassium was recorded.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, PotassiumJson))) with
        {
            Affected = [IntelligenceWorld.Potassium.ToString(), IntelligenceWorld.Sodium.ToString(), IntelligenceWorld.Potassium.ToString()],
        };

        var grounded = CitationVerifier.Verify(output, session.ReadSet);

        grounded.Affected.Should().Equal(IntelligenceWorld.Potassium);
        grounded.Dropped.Should().ContainSingle(d => d.Kind == DroppedItemKind.Affected && d.Reason == DropReason.AffectedNotRead);
    }

    [Fact]
    public async Task AnObjectMaskedFromTheAgent_CannotBeCited()
    {
        world.Visibility.Hide(IntelligenceWorld.Agent, IntelligenceWorld.Potassium);
        var session = await ReadPotassiumAsync();

        var grounded = CitationVerifier.Verify(
            Output(Claim("Potassium is high.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, PotassiumJson))),
            session.ReadSet);

        grounded.IsGrounded.Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-AI-4")]
    public async Task ObservationClaimsOmittingQuotedValues_AndUnquotedProseNumbers_AreDropped()
    {
        var session = await ReadPotassiumAsync();
        await AgentToolTests.CallAsync(session, KernelToolNames.GetNode, new { node = IntelligenceWorld.Site.ToString() });
        var output = Output(
            Claim("Potassium is elevated.", IntelligenceWorld.Potassium.ToString()),
            Claim("Potassium is 7.9 mmol/L while quoted as 6.2.", IntelligenceWorld.Potassium.ToString(), Quote(IntelligenceWorld.Potassium, PotassiumJson)),
            Claim("The site enrolled 40 participants.", IntelligenceWorld.Site.ToString()),
            Claim(
                $"Observation {IntelligenceWorld.Potassium} at {IntelligenceWorld.Site.Unversioned()} is 6.2 mmol/L.",
                IntelligenceWorld.Potassium.ToString(),
                Quote(IntelligenceWorld.Potassium, PotassiumJson)) with
            {
                Citations = [IntelligenceWorld.Potassium.ToString(), IntelligenceWorld.Site.Unversioned().ToString()],
            });

        var grounded = CitationVerifier.Verify(output, session.ReadSet);

        grounded.Claims.Should().ContainSingle()
            .Which.Text.Should().StartWith($"Observation {IntelligenceWorld.Potassium}");
        grounded.Dropped.Select(d => (d.Index, d.Reason)).Should().Equal(
            (0, DropReason.ValueMismatch),
            (1, DropReason.ValueMismatch),
            (2, DropReason.ValueMismatch));
    }

    [Fact]
    [KernelRule("K-AI-4")]
    public async Task UnpinnedAndVersionedNodeRefs_MatchWhenUnambiguous_AndRejectConflictingVersions()
    {
        var session = await ReadPotassiumAsync();
        var unpinned = IntelligenceWorld.Potassium.Unversioned();
        var pinnedV1 = new NodeRef(NodeKinds.Observation, IntelligenceWorld.Potassium.Id, 1);
        var pinnedV2 = IntelligenceWorld.Potassium;

        var output = Output(
            Claim("Unpinned citation with v2 value is 6.2 mmol/L.", unpinned.ToString(), Quote(pinnedV2, PotassiumJson)),
            Claim("Pinned v2 citation with unpinned value is 6.2 mmol/L.", pinnedV2.ToString(), Quote(unpinned, PotassiumJson)),
            Claim("Unpinned citation and value is 6.2 mmol/L.", unpinned.ToString(), Quote(unpinned, PotassiumJson)),
            Claim("Pinned v2 citation with conflicting v1 value is 6.2 mmol/L.", pinnedV2.ToString(), Quote(pinnedV1, PotassiumJson)));

        var grounded = CitationVerifier.Verify(output, session.ReadSet);

        grounded.Claims.Select(c => c.Text).Should().Equal(
            "Unpinned citation with v2 value is 6.2 mmol/L.",
            "Pinned v2 citation with unpinned value is 6.2 mmol/L.",
            "Unpinned citation and value is 6.2 mmol/L.");
        grounded.Dropped.Should().ContainSingle()
            .Which.Should().Match<DroppedItem>(d => d.Index == 3 && d.Reason == DropReason.ValueNotCited);
    }

    [Fact]
    [KernelRule("K-AI-4")]
    public void MultiVersionObservationReads_KeepEachFingerprint_AndRequireExplicitVersionPins()
    {
        var v1 = new NodeRef(NodeKinds.Observation, IntelligenceWorld.Potassium.Id, 1);
        var v2 = new NodeRef(NodeKinds.Observation, IntelligenceWorld.Potassium.Id, 2);
        var unpinned = IntelligenceWorld.Potassium.Unversioned();
        const string v1Json = """{"type":"quantity","value":5.8,"unit":"mmol/L"}""";

        var readSet = new RunReadSet();
        readSet.RecordValue(v1, ValueFingerprint.Of(v1Json)!);
        readSet.RecordValue(v2, ValueFingerprint.Of(PotassiumJson)!);

        readSet.ValueOf(v1).Should().Be(ValueFingerprint.Of(v1Json));
        readSet.ValueOf(v2).Should().Be(ValueFingerprint.Of(PotassiumJson));
        readSet.ValueOf(unpinned).Should().Be(ValueFingerprint.Of(PotassiumJson), "unpinned lookup falls back to the latest read");
        readSet.HasMultipleVersions(unpinned).Should().BeTrue();

        var output = Output(
            new AgentClaim(
                "Potassium rose from 5.8 to 6.2 mmol/L.",
                [v1.ToString(), v2.ToString()],
                [Quote(v1, v1Json), Quote(v2, PotassiumJson)]),
            Claim("Unpinned citation 6.2 mmol/L is ambiguous.", unpinned.ToString(), Quote(v2, PotassiumJson)),
            Claim("Unpinned value 6.2 mmol/L is ambiguous.", v2.ToString(), Quote(unpinned, PotassiumJson)),
            Claim("Wrong version value 6.2 mmol/L on v1.", v1.ToString(), Quote(v1, PotassiumJson)));

        var grounded = CitationVerifier.Verify(output, readSet);

        grounded.Claims.Select(c => c.Text).Should().Equal("Potassium rose from 5.8 to 6.2 mmol/L.");
        grounded.Dropped.Select(d => (d.Index, d.Reason)).Should().Equal(
            (1, DropReason.CitationNotRead),
            (2, DropReason.CitationNotRead),
            (3, DropReason.ValueMismatch));
    }

    private async Task<AgentToolSession> ReadPotassiumAsync()
    {
        var session = IntelligenceWorld.Open(world.Services());
        await AgentToolTests.CallAsync(session, KernelToolNames.GetNode, new { node = IntelligenceWorld.Potassium.ToString() });
        return session;
    }

    internal static AgentRunOutput Output(params AgentClaim[] claims) => new("Raise a query on the high potassium.", claims, [], ["query.raise"]);

    internal static AgentClaim Claim(string text, string citation, params QuotedValue[] values) => new(text, [citation], values);

    internal static QuotedValue Quote(NodeRef node, string json) => new(node.ToString(), JsonElement.Parse(json));
}
