using System;

using Cadence.Core.Domain;
using Cadence.Kernel.Identity;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Non-PII tenant-scoped policy governing validation, uniqueness scope, and search threshold for a patient identifier
/// type (<c>kernel.identifier_types</c>, <c>WORK-FEAT-740</c>, <c>WORK-FEAT-741</c>).
/// </summary>
public sealed class IdentifierTypePolicy : AggregateRoot<Guid>
{
    private IdentifierTypePolicy() { }

    private IdentifierTypePolicy(
        Guid id,
        TenantId tenantId,
        string code,
        string displayName,
        string? regexPattern,
        CheckDigitAlgorithm checkDigitAlgorithm,
        IdentifierUniquenessScope uniquenessScope,
        int minSearchLength,
        bool isRequiredForRegistration,
        bool isActive)
        : base(id)
    {
        TenantId = tenantId;
        Code = code;
        DisplayName = displayName;
        RegexPattern = regexPattern;
        CheckDigitAlgorithm = checkDigitAlgorithm;
        UniquenessScope = uniquenessScope;
        MinSearchLength = minSearchLength;
        IsRequiredForRegistration = isRequiredForRegistration;
        IsActive = isActive;
    }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string? RegexPattern { get; private set; }

    public CheckDigitAlgorithm CheckDigitAlgorithm { get; private set; }

    public IdentifierUniquenessScope UniquenessScope { get; private set; }

    public int MinSearchLength { get; private set; } = 3;

    public bool IsRequiredForRegistration { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Creates a new tenant-scoped identifier type policy.</summary>
    public static IdentifierTypePolicy Create(
        Guid id,
        TenantId tenantId,
        string code,
        string displayName,
        string? regexPattern,
        CheckDigitAlgorithm checkDigitAlgorithm,
        IdentifierUniquenessScope uniquenessScope,
        int minSearchLength = 3,
        bool isRequiredForRegistration = false,
        bool isActive = true) =>
        new(
            id,
            tenantId,
            code.Trim().ToUpperInvariant(),
            displayName.Trim(),
            string.IsNullOrWhiteSpace(regexPattern) ? null : regexPattern.Trim(),
            checkDigitAlgorithm,
            uniquenessScope,
            minSearchLength,
            isRequiredForRegistration,
            isActive);

    /// <summary>Updates mutable policy settings while preserving tenant and code identity.</summary>
    public void Update(
        string displayName,
        string? regexPattern,
        CheckDigitAlgorithm checkDigitAlgorithm,
        IdentifierUniquenessScope uniquenessScope,
        int minSearchLength,
        bool isRequiredForRegistration,
        bool isActive)
    {
        DisplayName = displayName.Trim();
        RegexPattern = string.IsNullOrWhiteSpace(regexPattern) ? null : regexPattern.Trim();
        CheckDigitAlgorithm = checkDigitAlgorithm;
        UniquenessScope = uniquenessScope;
        MinSearchLength = minSearchLength;
        IsRequiredForRegistration = isRequiredForRegistration;
        IsActive = isActive;
    }

    /// <summary>Builds the pure validation specification for <see cref="IdentifierValueValidator"/>.</summary>
    public IdentifierTypeValidationSpec ToValidationSpec() =>
        new(Code, RegexPattern, CheckDigitAlgorithm);

    /// <summary>Projects this entity into its public view DTO.</summary>
    public IdentifierTypePolicyView ToView() =>
        new(
            Id,
            TenantId,
            Code,
            DisplayName,
            RegexPattern,
            CheckDigitAlgorithm,
            UniquenessScope,
            MinSearchLength,
            IsRequiredForRegistration,
            IsActive);
}
