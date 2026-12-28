using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Standards;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// An automated query opens on the item its rule declares in <c>applicability.variable</c>, not on whichever item the
/// condition names first. EC02 comes from the ARC-01 pack as committed: its condition reads the mode before the reason.
/// </summary>
public sealed partial class ExecutionOutboxEditChecksPostgresTests
{
    private const string ObsSpecId = "OBS";
    private const string ObsSignal = "OBS.BC_SIGNAL";
    private const string ObsMode = "OBS.BC_MODE";
    private const string ObsReason = "OBS.BC_REASON";
    private const string ObsModeCodelist = "ARC01_MODE";
    private const string Arc01PackKey = "arc01-edit-checks";

    [Fact(DisplayName = "Ec02_ManualWithoutReason_OpensOnTheDeclaredReason_AndClosesWithItsRevision")]
    [KernelRule("K-RULE-3")]
    [KernelRule("K-FIND-1")]
    public async Task Ec02ManualWithoutReasonOpensOnTheDeclaredReasonAndClosesWithItsRevision()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, _, _, form) = await SeedStudyWithPinnedRulePackAsync(ct, ObsSpecId, Arc01PackKey, await ReadArc01PackAsync(ct));
        await RelayAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        var manual = await ManualModeAsync(crc, form, ct);

        var preview = await SendAsync<FormPreviewResponse>(
            crc,
            HttpMethod.Post,
            $"{FormEndpoints.RoutePrefix}/{form:D}/preview",
            reason: null,
            new { values = new[] { new { item_id = ObsSignal, value = Signal() }, new { item_id = ObsMode, value = manual } } },
            HttpStatusCode.OK,
            ct);
        var warning = preview.Warnings.Should().ContainSingle().Subject;
        warning.RuleId.Should().Be("EC02");

        await SaveObsAsync(crc, form, "Entered from the device", ct, (ObsSignal, Signal(), 0), (ObsMode, manual, 0));
        await RelayAsync(ct);

        var opened = (await QueriesAsync(monitor, form, ct)).Should().ContainSingle().Subject;
        opened.ItemId.Should().Be(ObsReason, "EC02 declares the reason as the item it is about");
        opened.ItemId.Should().Be(warning.ItemId, "the preview and the saved query name the same item");
        opened.Should().Match<FormQueryResponse>(q => q.Status == "open" && q.Origin == "system" && q.Revision == 1 && !q.ValueChanged);

        await SaveObsAsync(crc, form, "Reason added", ct, (ObsReason, Text("Automatic reading failed"), 1));
        await RelayAsync(ct);

        var closed = (await QueriesAsync(monitor, form, ct)).Should().ContainSingle().Subject;
        closed.QueryId.Should().Be(opened.QueryId);
        closed.Should().Match<FormQueryResponse>(
            q => q.Status == "closed" && q.ItemId == ObsReason && q.Revision == 1 && q.CurrentRevision == 2 && q.ValueChanged,
            "the revision link shows the change that resolved it");
    }

    /// <summary>
    /// The item is part of a finding's identity. A discrepancy already open under the condition's first item keeps that
    /// item until it resolves, so its query is neither closed as passed nor asked twice.
    /// </summary>
    [Fact(DisplayName = "Ec02_OpenBeforeTheDeclaredItemWasRead_KeepsItsQueryUntilResolved_ThenOpensOnTheReason")]
    [KernelRule("K-FIND-1")]
    public async Task Ec02OpenBeforeTheDeclaredItemWasReadKeepsItsQueryUntilResolvedThenOpensOnTheReason()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var declared = await ReadArc01PackAsync(ct);
        var undeclared = JsonNode.Parse(declared.GetRawText())!;
        foreach (var rule in undeclared["rules"]!.AsArray())
        {
            rule!["applicability"]!.AsObject().Remove("variable");
        }

        // With no declared variable, the finding is identified exactly as it was before the declared one was read.
        var (code, tenant, study, _, form) = await SeedStudyWithPinnedRulePackAsync(ct, ObsSpecId, Arc01PackKey, JsonSerializer.SerializeToElement(undeclared));
        await RelayAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        var manual = await ManualModeAsync(crc, form, ct);
        await SaveObsAsync(crc, form, "Entered from the device", ct, (ObsSignal, Signal(), 0), (ObsMode, manual, 0));
        await RelayAsync(ct);
        var earlier = (await QueriesAsync(monitor, form, ct)).Should().ContainSingle().Subject;
        earlier.ItemId.Should().Be(ObsMode, "a rule with no declared variable keeps the condition's order");

        await PinRulePackAsync(tenant, study, (await fixture.Standards.ListStandardVersionsAsync(tenant, ct)).Single().Id, Arc01PackKey, declared, ct);
        await SaveObsAsync(crc, form, "Signal corrected", ct, (ObsSignal, Signal(51m), 1));
        await RelayAsync(ct);
        (await QueriesAsync(monitor, form, ct)).Should().ContainSingle()
            .Which.Should().Match<FormQueryResponse>(q => q.QueryId == earlier.QueryId && q.Status == "open" && q.ItemId == ObsMode);

        await SaveObsAsync(crc, form, "Reason added", ct, (ObsReason, Text("Automatic reading failed"), 0));
        await RelayAsync(ct);
        (await QueriesAsync(monitor, form, ct)).Should().ContainSingle()
            .Which.Should().Match<FormQueryResponse>(q => q.QueryId == earlier.QueryId && q.Status == "closed");

        await SaveObsAsync(crc, form, "Reason entered in error", ct, (ObsReason, new { type = "missing", reason = "Unknown" }, 1));
        await RelayAsync(ct);
        (await QueriesAsync(monitor, form, ct)).Where(q => q.Status == "open").Should().ContainSingle()
            .Which.Should().Match<FormQueryResponse>(q => q.QueryId != earlier.QueryId && q.ItemId == ObsReason);
    }

    private static object Signal(decimal value = 50m) => new { type = "quantity", value, unit = "1" };

    private static object Text(string value) => new { type = "text", value };

    private static async Task<object> ManualModeAsync(HttpClient crc, Guid form, CancellationToken ct)
    {
        var view = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}", null, null, HttpStatusCode.OK, ct);
        return new { type = "coded", code_system_version_id = view.Items.Single(i => i.ItemId == ObsMode).CodeSystemVersionId!.Value, code = "MANUAL" };
    }

    private static Task<FormSavedResponse> SaveObsAsync(
        HttpClient crc, Guid form, string reason, CancellationToken ct, params (string ItemId, object Value, int ExpectedRevision)[] values) =>
        SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            reason,
            new { values = values.Select(v => new { item_id = v.ItemId, value = v.Value, expected_revision = v.ExpectedRevision }).ToArray() },
            HttpStatusCode.OK,
            ct);

    private static Task<FormQueryResponse[]> QueriesAsync(HttpClient monitor, Guid form, CancellationToken ct) =>
        SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/{form:D}/queries", null, null, HttpStatusCode.OK, ct);

    private static async Task<JsonElement> ReadArc01PackAsync(CancellationToken ct)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Cadence.slnx")))
        {
            root = root.Parent;
        }

        using var pack = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(root!.FullName, "tests", "fixtures", "usdm", "arc01", "arc01-edit-checks.rulepack.json"), ct));
        return pack.RootElement.Clone();
    }
}
