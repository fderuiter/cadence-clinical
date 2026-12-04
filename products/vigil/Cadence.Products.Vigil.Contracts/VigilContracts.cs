using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Vigil.Contracts;

/// <summary>Registers a safety case linked to a pseudonymous participant and an adverse-event record.</summary>
public sealed record RegisterSafetyCase(string EventCode, ClinicalParticipantId ParticipantKey, string ReportedTerm, DateOnly OnsetDate, bool IsSerious, string Reason);

/// <summary>Scope-bound safety case evidence owned by Vigil.</summary>
public sealed record SafetyCaseSummary(Guid Id, string EventCode, string ReportedTerm, DateOnly OnsetDate, bool IsSerious);

/// <summary>Requests comparison of a specific Folio SAE eCRF revision against a Vigil case.</summary>
public sealed record ReconcileSae(Guid FolioFormId, long ExpectedFolioRevision, string Reason);

/// <summary>A discrepant SAE field name. Source values remain in their owning records.</summary>
public sealed record SaeDiscrepancy(string Field);

/// <summary>Immutable result of comparing Folio SAE form evidence against a Vigil safety case.</summary>
public sealed record SaeReconciliationSummary(Guid Id, Guid SafetyCaseId, Guid FolioFormId, long FolioRevision, string ComparisonVersion, IReadOnlyList<SaeDiscrepancy> Discrepancies);

/// <summary>Registers a masked dossier for a candidate event with discordant reader decisions.</summary>
public sealed record RegisterCecDossier(string DossierId, Guid SafetyCaseId, string MaskedSubjectCode, string ReaderOneClassification, string ReaderTwoClassification, string Reason);

/// <summary>Records a chair's final classification and explicit signing intent for one dossier revision.</summary>
public sealed record ChairAdjudication(string FinalClassification, string? FinalSubtype, DateOnly FinalOnsetDate, string Rationale, string SigningIntent, long ExpectedVersionIndex);

/// <summary>Blinded projection without participant identity, site, treatment, or allocation.</summary>
public sealed record CecDossierSummary(string DossierId, string MaskedSubjectCode, string ReportedTerm, DateOnly ReportedOnsetDate, string WorkflowStatus, long VersionIndex, CecDetermination? Determination);

/// <summary>Signed chair determination exposed to blinded readers.</summary>
public sealed record CecDetermination(string FinalClassification, string? FinalSubtype, DateOnly FinalOnsetDate, string Rationale, string SignerId, string SigningIntent, DateTimeOffset SignedAtUtc, string RecordDigest);

/// <summary>Vigil's typed cross-product safety case query surface.</summary>
public interface IVigilSafetyCases
{
    /// <summary>Returns evidence only within the verified caller's tenant, study and site.</summary>
    Task<SafetyCaseSummary?> FindAsync(GxPCallerContext caller, ClinicalStudyId study, ClinicalSiteId site, Guid caseId, CancellationToken cancellationToken);
}
