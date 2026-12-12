using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Mono.Cecil;
using Mono.Cecil.Cil;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Enforces <c>PLAT-FEAT-703</c> Req 8 across 100% of production Cadence assemblies: prohibits EF Core bulk physical
/// deletes (<c>ExecuteDelete</c> / <c>ExecuteDeleteAsync</c>) that bypass <c>GxPAuditInterceptor</c> and
/// <c>GxPDeletionDispositionGuard</c>. Only <c>PostgresSigTokenUseStore</c> (non-<c>IGxPAuditable</c> replay-token
/// pruning guarded by <c>ILegalHoldGuard</c> and <c>SigTokenRetentionOptions</c>) is permitted.
/// </summary>
public class RegulatedPhysicalDeleteSentinelTests
{
    private static readonly Lazy<IReadOnlyList<Assembly>> AllProductionAssemblies =
        new(KernelBoundaryRules.LoadAllProductionCadenceAssemblies);

    private static readonly HashSet<string> PermittedExecuteDeleteTypes = new(StringComparer.Ordinal)
    {
        "Cadence.Database.Signatures.PostgresSigTokenUseStore`1",
    };

    [Fact(DisplayName = "ExecuteDelete_OutsidePermittedTokenPruner_MustBeZeroAcrossAllProductionAssemblies")]
    [Trait("Category", "Architecture")]
    public void ExecuteDeleteOutsidePermittedTokenPrunerMustBeZeroAcrossAllProductionAssemblies()
    {
        AllProductionAssemblies.Value.Should().NotBeEmpty();

        IReadOnlyList<string> violations = FindUnpermittedExecuteDeleteCalls(AllProductionAssemblies.Value);

        violations.Should().BeEmpty(
            "EF Core ExecuteDelete/ExecuteDeleteAsync bypasses GxPAuditInterceptor and GxPDeletionDispositionGuard " +
            "(PLAT-FEAT-703 Req 8). Soft-retire regulated records instead of executing bulk physical deletes.");
    }

    [Fact(DisplayName = "ExecuteDelete_Sentinel_Bites_OnSyntheticSyncAndAsyncBypass")]
    [Trait("Category", "Architecture")]
    public void ExecuteDeleteSentinelBitesOnSyntheticSyncAndAsyncBypass()
    {
        IReadOnlyList<string> syntheticViolations = FindUnpermittedExecuteDeleteCalls(
            [typeof(RegulatedPhysicalDeleteSentinelTests).Assembly],
            outerType => outerType.FullName == typeof(SyntheticExecuteDeleteBypassFixture).FullName);

        syntheticViolations.Should().Contain(v => v.Contains("DeleteSync->EntityFrameworkQueryableExtensions.ExecuteDelete", StringComparison.Ordinal));
        syntheticViolations.Should().Contain(v => v.Contains("DeleteAsync->EntityFrameworkQueryableExtensions.ExecuteDeleteAsync", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> FindUnpermittedExecuteDeleteCalls(
        IEnumerable<Assembly> assemblies,
        Func<TypeDefinition, bool>? typeFilter = null)
    {
        var violations = new List<string>();
        foreach (Assembly assembly in assemblies.OrderBy(a => a.GetName().Name, StringComparer.Ordinal))
        {
            string assemblyName = assembly.GetName().Name!;
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            foreach (TypeDefinition type in module.GetTypes())
            {
                TypeDefinition outerType = UnwrapOuterType(type);
                if (typeFilter is not null && !typeFilter(outerType))
                {
                    continue;
                }

                string outerTypeName = outerType.FullName.Replace('/', '.');
                if (PermittedExecuteDeleteTypes.Contains(outerTypeName))
                {
                    continue;
                }

                foreach (MethodDefinition method in type.Methods.Where(m => m.HasBody))
                {
                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
                            && instruction.Operand is MethodReference target
                            && target.Name is "ExecuteDelete" or "ExecuteDeleteAsync")
                        {
                            string declaring = target.DeclaringType.Name;
                            violations.Add($"{assemblyName}|{outerTypeName}.{ResolveLogicalMethod(type, method)}->{declaring}.{target.Name}");
                        }
                    }
                }
            }
        }

        return violations;
    }

    private static TypeDefinition UnwrapOuterType(TypeDefinition type)
    {
        TypeDefinition current = type;
        while (current.DeclaringType is not null && current.Name.Contains('<', StringComparison.Ordinal))
        {
            current = current.DeclaringType;
        }

        return current;
    }

    private static string ResolveLogicalMethod(TypeDefinition type, MethodDefinition method)
    {
        string source = type.Name.Contains('<', StringComparison.Ordinal) ? type.Name : method.Name;
        int start = source.IndexOf('<', StringComparison.Ordinal);
        int end = start >= 0 ? source.IndexOf('>', start + 1) : -1;
        return start >= 0 && end > start + 1 ? source[(start + 1)..end] : method.Name;
    }
}

internal static class SyntheticExecuteDeleteBypassFixture
{
    public static int DeleteSync(IQueryable<string> query) => query.ExecuteDelete();

    public static Task<int> DeleteAsync(IQueryable<string> query, CancellationToken ct) =>
        query.ExecuteDeleteAsync(ct);
}
