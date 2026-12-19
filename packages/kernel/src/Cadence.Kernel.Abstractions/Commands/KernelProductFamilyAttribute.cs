using System;
using System.Collections.Generic;

using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Declares the commercial <see cref="ProductFamily"/> entitlement(s) required to execute a kernel command,
/// or marks the command as exempt from product-family checks (such as trial tier or entitlement lifecycle commands).
/// May also be applied at the assembly level (optionally scoped by <see cref="NamespacePrefix"/>) to supply a
/// deterministic default product family for every command in a module or namespace.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class KernelProductFamilyAttribute : Attribute
{
    /// <summary>
    /// Initializes a new <see cref="KernelProductFamilyAttribute"/> with no explicit families
    /// (typically paired with <see cref="ExemptFromFamilyCheck"/> set to <see langword="true"/>).
    /// </summary>
    public KernelProductFamilyAttribute()
    {
        Families = [];
    }

    /// <summary>
    /// Initializes a new <see cref="KernelProductFamilyAttribute"/> requiring entitlement to at least one of
    /// <paramref name="families"/>.
    /// </summary>
    /// <param name="families">One or more <see cref="ProductFamily"/> values satisfying the command's entitlement check.</param>
    public KernelProductFamilyAttribute(params ProductFamily[] families)
    {
        ArgumentNullException.ThrowIfNull(families);
        Families = families;
    }

    /// <summary>Gets the product families that satisfy this command's entitlement requirement (any one suffices).</summary>
    public IReadOnlyList<ProductFamily> Families { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the command is exempt from product-family entitlement checks
    /// (for example, trial tier switching and entitlement grant/revoke commands).
    /// </summary>
    public bool ExemptFromFamilyCheck { get; init; }

    /// <summary>
    /// Gets or sets an optional namespace prefix when this attribute is applied at the assembly level,
    /// scoping the default family to commands whose namespace starts with this prefix.
    /// </summary>
    public string? NamespacePrefix { get; init; }
}
