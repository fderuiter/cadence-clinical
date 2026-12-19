using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Resolves declarative <see cref="KernelProductFamilyAttribute"/> policy metadata for kernel and module commands,
/// preserving deterministic fallback semantics: explicit class attribute → assembly-level namespace-prefix attribute →
/// assembly-level default attribute → any entitled product family.
/// </summary>
public sealed class KernelCommandPolicyCatalog
{
    /// <summary>Shared default catalog instance.</summary>
    public static KernelCommandPolicyCatalog Default { get; } = new();

    /// <summary>All commercial product families, used as the fallback when a command declares no specific family.</summary>
    public static IReadOnlyList<ProductFamily> AnyEntitledCommandFamilies { get; } =
    [
        ProductFamily.Blueprint,
        ProductFamily.Capture,
        ProductFamily.Orbit,
        ProductFamily.Engage,
        ProductFamily.Allocate,
        ProductFamily.Vigil,
        ProductFamily.Lens,
        ProductFamily.Assure,
    ];

    private readonly ConcurrentDictionary<Type, IReadOnlyList<ProductFamily>?> _cache = new();

    /// <summary>
    /// Resolves the commercial product families required to execute <paramref name="commandType"/>,
    /// or <see langword="null"/> when the command is explicitly exempt from product-family checks.
    /// </summary>
    /// <param name="commandType">The concrete <see cref="ICommand"/> CLR type.</param>
    /// <returns>The list of acceptable product families (any one suffices), or <see langword="null"/> if exempt.</returns>
    public IReadOnlyList<ProductFamily>? ResolveRequiredFamilies(Type commandType)
    {
        ArgumentNullException.ThrowIfNull(commandType);
        return _cache.GetOrAdd(commandType, ResolveUncached);
    }

    private static IReadOnlyList<ProductFamily>? ResolveUncached(Type commandType)
    {
        var classAttributes = commandType.GetCustomAttributes<KernelProductFamilyAttribute>(inherit: false).ToArray();
        if (classAttributes.Length > 0)
        {
            if (Array.Exists(classAttributes, static a => a.ExemptFromFamilyCheck))
            {
                return null;
            }

            var classFamilies = classAttributes.SelectMany(static a => a.Families).Distinct().ToArray();
            if (classFamilies.Length > 0)
            {
                return classFamilies;
            }
        }

        var assemblyAttributes = commandType.Assembly.GetCustomAttributes<KernelProductFamilyAttribute>().ToArray();
        if (assemblyAttributes.Length > 0)
        {
            string ns = commandType.Namespace ?? string.Empty;

            // Most-specific matching namespace prefix wins over assembly-wide default.
            var matchingPrefix = assemblyAttributes
                .Where(a => !string.IsNullOrWhiteSpace(a.NamespacePrefix)
                    && ns.StartsWith(a.NamespacePrefix, StringComparison.Ordinal))
                .OrderByDescending(static a => a.NamespacePrefix!.Length)
                .FirstOrDefault();

            if (matchingPrefix is not null)
            {
                return ResolveAttributeFamilies(matchingPrefix);
            }

            var assemblyDefault = Array.Find(assemblyAttributes, static a => string.IsNullOrWhiteSpace(a.NamespacePrefix));
            if (assemblyDefault is not null)
            {
                return ResolveAttributeFamilies(assemblyDefault);
            }
        }

        return AnyEntitledCommandFamilies;
    }

    private static IReadOnlyList<ProductFamily>? ResolveAttributeFamilies(KernelProductFamilyAttribute attribute)
    {
        if (attribute.ExemptFromFamilyCheck)
        {
            return null;
        }

        return attribute.Families.Count > 0 ? attribute.Families : AnyEntitledCommandFamilies;
    }
}
