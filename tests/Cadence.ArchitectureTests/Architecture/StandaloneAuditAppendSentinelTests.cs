using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Products.Atlas.Persistence;

using FluentAssertions;

using Mono.Cecil;
using Mono.Cecil.Cil;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Keeps every audited state change and its Merkle audit entry in one transaction (21 CFR 11.10(e)).
/// <c>AppendAsync</c> and <c>Append</c> commit the entry on their own connection, so a failed or retried write leaves an
/// entry for a record that was never stored. State-changing code must call <c>StageAppendAsync</c> with its own
/// <c>DbContext</c> inside <c>ExecuteGxPProductWriteAsync</c>.
/// </summary>
public class StandaloneAuditAppendSentinelTests
{
    private static readonly Lazy<IReadOnlyList<string>> ProductionCallers =
        new(static () => FindStandaloneAppendCallers(KernelBoundaryRules.LoadAllProductionCadenceAssemblies()));

    /// <summary>
    /// Methods that may commit an audit entry on its own, each with the reason no state change can be separated from it.
    /// A denied or failed operation that stores nothing belongs here. A state change never does.
    /// </summary>
    private static readonly Dictionary<string, string> PermittedStandaloneAppends = new(StringComparer.Ordinal)
    {
        ["Cadence.Core.GxP.Audit.CoreGxPMerkleAuditBridge.Append"] = "Forwards the host-level audit port.",
        ["Cadence.Core.GxP.Audit.CoreGxPMerkleAuditBridge.AppendAsync"] = "Forwards the host-level audit port.",
        ["Cadence.Core.GxP.Audit.CoreGxPMerkleAuditBridge.AppendWithActiveWrite"] = "Appends alone only when no write is open.",
        ["Cadence.Core.GxP.Audit.IGxPMerkleAuditService.AppendAsync"] = "Default body of the audit port itself.",
        ["Cadence.Core.GxP.Audit.InMemoryGxPMerkleAuditService`1.AppendAsync"] = "In-memory service, no database state.",
        ["Cadence.Core.GxP.Audit.InMemoryGxPMerkleAuditService`1.StageAppendAsync"] =
            "In-memory service, no transaction to join.",
        ["Cadence.Core.GxP.Audit.InMemoryGxPMerkleAuditService.AppendWithActiveWrite"] =
            "In-memory service: appends after the open write commits, or alone when none is open.",
        ["Cadence.Core.GxP.Audit.ConsentDisclosureAuditService.RecordDecision"] =
            "In-memory ledger. The PostgreSQL ledger stages its entry with the decision row.",
        ["Cadence.Core.GxP.Execution.InMemoryGxPEnrollmentService.ScreenAsync"] = "In-memory service, no database state.",
        ["Cadence.Core.GxP.Execution.InMemoryGxPEnrollmentService.ChangeStatusAsync"] = "In-memory service, no database state.",
        ["Cadence.Core.GxP.Execution.PostgresGxPEnrollmentService.AppendEnrollmentAuditInTxAsync"] =
            "Fallback for non-PostgreSQL test providers. On PostgreSQL the entry is written in the enrollment transaction.",
        ["Cadence.Core.GxP.Commands.GxPCommandDispatcher.DispatchAsync"] =
            "Dispatch log written after the handler, which audits its own state change in its own transaction.",
        ["Cadence.Products.Atlas.Delegation.AtlasDelegationService.TryAuditCompensationFailureAsync"] =
            "Records that a compensation failed after the delegation write rolled back. No Atlas state changes.",
        ["Cadence.Products.Beacon.Consent.BeaconConsentService.AuditComprehensionFailureAsync"] =
            "Records a failed comprehension attempt. No Beacon state changes.",
        ["Cadence.Products.Beacon.Consent.BeaconConsentService.AuditComprehensionPassAsync"] =
            "Records a passed comprehension attempt. The token is signed, not stored.",
        ["Cadence.Products.Beacon.Consent.BeaconConsentService.IssueCoordinatorLivenessFallbackAsync"] =
            "Records an issued liveness token. The token is signed, not stored.",
        ["Cadence.Products.Beacon.Consent.BeaconConsentService.VerifyParticipantLivenessAsync"] =
            "Records a liveness result. The token is signed, not stored.",
    };

    /// <summary>
    /// Known unfixed code, by namespace or method prefix, with the ticket that removes it. Temporary: delete each line
    /// with its fix, and list any denial-only method that remains in <see cref="PermittedStandaloneAppends"/>.
    /// </summary>
    private static readonly Dictionary<string, string> PendingFixPrefixes = new(StringComparer.Ordinal)
    {
        ["Cadence.Products.Allocate."] = "CAD-3349",
    };

    [Fact(DisplayName = "StandaloneAuditAppend_OutsideReasonedAllowList_MustBeZeroAcrossAllProductionAssemblies")]
    [Trait("Category", "Architecture")]
    public void StandaloneAuditAppendOutsideReasonedAllowListMustBeZeroAcrossAllProductionAssemblies()
    {
        IEnumerable<string> violations = ProductionCallers.Value
            .Where(static caller => !PermittedStandaloneAppends.ContainsKey(caller)
                && !PendingFixPrefixes.Keys.Any(prefix => caller.StartsWith(prefix, StringComparison.Ordinal)));

        string.Join(Environment.NewLine, violations).Should().BeEmpty(
            "AppendAsync commits the audit entry apart from the state it describes. Call StageAppendAsync with the " +
            "caller's DbContext inside ExecuteGxPProductWriteAsync, or add a reasoned entry for a denial that stores nothing.");
    }

    [Fact(DisplayName = "StandaloneAuditAppend_AllowList_HasNoStaleEntries")]
    [Trait("Category", "Architecture")]
    public void StandaloneAuditAppendAllowListHasNoStaleEntries()
    {
        IEnumerable<string> stale = PermittedStandaloneAppends.Keys.Except(ProductionCallers.Value, StringComparer.Ordinal);

        string.Join(Environment.NewLine, stale).Should().BeEmpty(
            "an entry that no longer matches a call would silently permit a new one under the same name");
    }

    [Fact(DisplayName = "StandaloneAuditAppend_Sentinel_Bites_OnEveryAuditPort")]
    [Trait("Category", "Architecture")]
    public void StandaloneAuditAppendSentinelBitesOnEveryAuditPort()
    {
        string fixture = typeof(SyntheticStandaloneAuditAppendFixture).FullName!;

        FindStandaloneAppendCallers(
                [typeof(StandaloneAuditAppendSentinelTests).Assembly],
                outerType => outerType.FullName == fixture)
            .Should().BeEquivalentTo(
                $"{fixture}.AppendInsideLambda",
                $"{fixture}.AppendThroughConcreteService",
                $"{fixture}.AppendThroughHostPort");
    }

    private static IReadOnlyList<string> FindStandaloneAppendCallers(
        IEnumerable<Assembly> assemblies,
        Func<TypeDefinition, bool>? typeFilter = null)
    {
        var callers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Assembly assembly in assemblies)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            foreach (TypeDefinition type in module.GetTypes())
            {
                TypeDefinition outerType = DirectStateWriteRules.UnwrapOuterType(type);
                if (typeFilter is not null && !typeFilter(outerType))
                {
                    continue;
                }

                foreach (MethodDefinition method in type.Methods.Where(static m => m.HasBody))
                {
                    if (method.Body.Instructions.Any(IsStandaloneAppend))
                    {
                        string logicalMethod = DirectStateWriteRules.ResolveLogicalMethodName(type, method);
                        callers.Add($"{outerType.FullName.Replace('/', '.')}.{logicalMethod}");
                    }
                }
            }
        }

        return [.. callers];
    }

    // Ldftn and Ldvirtftn catch a method group handed to a delegate, such as retry(audit.AppendAsync).
    private static bool IsStandaloneAppend(Instruction instruction) =>
        instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Ldftn or Code.Ldvirtftn
        && instruction.Operand is MethodReference { Name: "Append" or "AppendAsync" } target
        && target.DeclaringType.Namespace == typeof(IGxPMerkleAuditService).Namespace
        && target.DeclaringType.Name.Contains("MerkleAudit", StringComparison.Ordinal);
}

internal static class SyntheticStandaloneAuditAppendFixture
{
    public static Func<CancellationToken, Task> AppendInsideLambda(
        IGxPMerkleAuditService<AtlasDbContext> audit,
        GxPAuditEntryInput input) =>
        async ct => await audit.AppendAsync(input, ct).ConfigureAwait(false);

    public static Task AppendThroughConcreteService(
        PostgresGxPMerkleAuditService<AtlasDbContext> audit,
        GxPAuditEntryInput input,
        CancellationToken ct) =>
        audit.AppendAsync(input, ct);

    public static GxPAuditChainEntry AppendThroughHostPort(IGxPMerkleAuditService audit, GxPAuditEntryInput input) =>
        audit.Append(input);

    public static Task StageWithCallerContext(
        IGxPMerkleAuditService<AtlasDbContext> audit,
        AtlasDbContext db,
        GxPAuditEntryInput input,
        CancellationToken ct) =>
        audit.StageAppendAsync(db, input, ct);
}
