using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Tmf;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// eTMF/eISF essential clinical document filing and retrieval service backed by
/// <see cref="AtlasDbContext"/>, <see cref="IAtlasEssentialDocumentStoragePort"/>, and Merkle-chained audit records.
/// </summary>
public sealed partial class AtlasDocumentService(
    AtlasDbContext db,
    IAtlasEssentialDocumentStoragePort storagePort,
    IGxPClock clock,
    IGxPMerkleAuditService<AtlasDbContext> auditService,
    IConfiguration? configuration = null) : IAtlasDocumentService
{
    public const long DefaultMaxPayloadBytes = 25L * 1024L * 1024L;

    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAtlasEssentialDocumentStoragePort _storagePort = storagePort ?? throw new ArgumentNullException(nameof(storagePort));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly long _maxPayloadBytes = ResolveMaxPayloadBytes(configuration);

    internal static long ResolveMaxPayloadBytes(IConfiguration? configuration)
    {
        long? configured = configuration?.GetValue<long?>("Atlas:Documents:MaxPayloadBytes");
        return configured is > 0 ? configured.Value : DefaultMaxPayloadBytes;
    }

    public async Task<EssentialDocumentDescriptor> FileDocumentAsync(
        GxPCallerContext caller,
        EssentialDocumentFilingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.TmfZoneCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ContentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentNullException.ThrowIfNull(request.ContentBytes);

        if (request.ContentBytes.LongLength > _maxPayloadBytes)
        {
            throw new AtlasDocumentPayloadTooLargeException(request.ContentBytes.LongLength, _maxPayloadBytes);
        }

        ValidateUploadHasNoClientSignatureOrApprovalAssertion(request);

        Result<DiaTmfArtifactDefinition> taxonomyResult = DiaTmfTaxonomy.ValidateArtifactCode(request.TmfZoneCode);
        if (taxonomyResult.IsFailure)
        {
            throw new ArgumentException(taxonomyResult.Error!.Description, nameof(request));
        }

        DiaTmfArtifactDefinition taxonomy = taxonomyResult.Value!;
        Guid documentId = Guid.CreateVersion7();
        DateTimeOffset filedAtUtc = _clock.UtcNow;
        string tmfZoneCode = taxonomy.ArtifactCode;
        string title = request.Title.Trim();
        string fileName = request.FileName.Trim();
        string contentType = request.ContentType.Trim();
        string trimmedReason = request.ReasonForChange.Trim();
        string status = string.IsNullOrWhiteSpace(request.Status)
            ? "DRAFT"
            : request.Status.Trim().ToUpperInvariant();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            (string storageKey, string sha256Digest) = await _storagePort
                .StoreAsync(request.TenantKey, documentId, contentType, request.ContentBytes, ct)
                .ConfigureAwait(false);

            string payloadJson = JsonSerializer.Serialize(new
            {
                document_id = documentId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                tmf_zone_code = tmfZoneCode,
                tmf_zone = taxonomy.Zone,
                tmf_section = taxonomy.Section,
                artifact_name = taxonomy.ArtifactName,
                status,
                title,
                file_name = fileName,
                content_type = contentType,
                size_bytes = request.ContentBytes.LongLength,
                sha256_digest = sha256Digest,
                storage_key = storageKey,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "FILE_ESSENTIAL_DOCUMENT",
                    "AtlasEssentialDocumentRecord",
                    documentId.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    filedAtUtc),
                ct).ConfigureAwait(false);

            var entity = new AtlasEssentialDocumentRecord
            {
                Id = documentId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                TmfZoneCode = tmfZoneCode,
                TmfZone = taxonomy.Zone,
                TmfSection = taxonomy.Section,
                ArtifactName = taxonomy.ArtifactName,
                Status = status,
                Title = title,
                FileName = fileName,
                ContentType = contentType,
                SizeBytes = request.ContentBytes.LongLength,
                Sha256Digest = sha256Digest,
                StorageKey = storageKey,
                AuditBlockHash = audit.BlockHash,
                Signer = null,
                SignedAtUtc = null,
                SignatureReceiptId = null,
                SignatureManifestation = null,
                FiledAtUtc = filedAtUtc,
                CreatedAt = filedAtUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = trimmedReason,
                VersionIndex = 1,
            };

            await _db.EssentialDocumentRecords.AddAsync(entity, ct).ConfigureAwait(false);
            return MapToDescriptor(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)?> RetrieveDocumentAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || documentId == Guid.Empty)
        {
            return null;
        }

        AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            return null;
        }

        EssentialDocumentPayload? payload = await _storagePort
            .RetrieveAsync(tenantKey, record.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        if (payload is null)
        {
            return null;
        }

        byte[] expectedDigestBytes = Encoding.UTF8.GetBytes(record.Sha256Digest);
        byte[] payloadDigestBytes = Encoding.UTF8.GetBytes(payload.Sha256Digest);
        if (expectedDigestBytes.Length != payloadDigestBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedDigestBytes, payloadDigestBytes))
        {
            throw new InvalidOperationException(
                $"Essential document '{documentId:D}' digest mismatch between metadata record and stored binary payload.");
        }

        return (MapToDescriptor(record), payload);
    }

    public async Task<IReadOnlyList<EssentialDocumentDescriptor>> ListDocumentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        IQueryable<AtlasEssentialDocumentRecord> query = _db.EssentialDocumentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey);

        if (siteKey.HasValue)
        {
            ClinicalSiteId targetSite = siteKey.Value;
            query = query.Where(d => d.SiteKey == targetSite);
        }

        List<AtlasEssentialDocumentRecord> records = await query
            .OrderBy(static d => d.FiledAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(MapToDescriptor).ToArray();
    }

    public async Task<AtlasFilingCompletenessReport> EvaluateCompletenessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        IReadOnlyList<string> expectedArtifactCodes,
        DateTimeOffset? cutoffUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        ArgumentNullException.ThrowIfNull(expectedArtifactCodes);

        IReadOnlyList<string> requestedCodes;
        if (expectedArtifactCodes.Count > 0)
        {
            requestedCodes = expectedArtifactCodes;
        }
        else if (siteKey.HasValue)
        {
            requestedCodes = ["05.02.01", "05.02.02", "05.02.03", "05.02.04"];
        }
        else
        {
            requestedCodes = ["01.01.01", "02.01.01", "05.02.01", "05.02.03"];
        }

        var expectedSpecs = new List<TmfExpectedArtifactSpec>(requestedCodes.Count);
        string? siteCodeFilter = siteKey?.Value.ToString("D");
        foreach (string rawCode in requestedCodes)
        {
            if (DiaTmfTaxonomy.TryResolveByCode(rawCode, out DiaTmfArtifactDefinition? byCode) && byCode is not null)
            {
                string? specSite = string.Equals(byCode.ScopeLevel, "Site", StringComparison.OrdinalIgnoreCase)
                    ? siteCodeFilter
                    : null;
                expectedSpecs.Add(new TmfExpectedArtifactSpec(byCode.ArtifactName, byCode.ArtifactCode, specSite));
                continue;
            }

            if (DiaTmfTaxonomy.TryResolveByName(rawCode, out DiaTmfArtifactDefinition? byName) && byName is not null)
            {
                string? specSite = string.Equals(byName.ScopeLevel, "Site", StringComparison.OrdinalIgnoreCase)
                    ? siteCodeFilter
                    : null;
                expectedSpecs.Add(new TmfExpectedArtifactSpec(byName.ArtifactName, byName.ArtifactCode, specSite));
                continue;
            }

            throw new ArgumentException(
                $"Expected artifact '{rawCode}' is not a valid DIA TMF {DiaTmfTaxonomy.DefaultEdition} code or artifact name.",
                nameof(expectedArtifactCodes));
        }

        IQueryable<AtlasEssentialDocumentRecord> query = _db.EssentialDocumentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey);

        if (siteKey.HasValue)
        {
            ClinicalSiteId targetSite = siteKey.Value;
            query = query.Where(d => d.SiteKey == targetSite);
        }

        List<AtlasEssentialDocumentRecord> records = await query
            .OrderBy(static d => d.FiledAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var snapshots = records.Select(static r => new TmfFiledArtifactSnapshot(
            r.Id.ToString("D"),
            r.SiteKey.Value.ToString("D"),
            r.Status,
            r.ArtifactName,
            r.TmfZoneCode,
            r.FileName,
            r.VersionIndex,
            IsVerifiedSigned(r),
            r.FiledAtUtc)).ToArray();

        TmfCompletenessEvaluation evaluation = TmfCompletenessEvaluator.Evaluate(
            expectedSpecs,
            snapshots,
            cutoffUtc);

        var items = evaluation.PerArtifactDetail.Select(static d => new AtlasArtifactCompletenessItem(
            d.ArtifactCode,
            d.ArtifactType,
            d.Scope,
            d.Status,
            Guid.TryParse(d.DocumentId, out Guid parsedId) ? parsedId : null,
            d.VersionIndex)).ToArray();

        return new AtlasFilingCompletenessReport(
            tenantKey,
            studyKey,
            siteKey,
            DiaTmfTaxonomy.DefaultEdition,
            evaluation.IsComplete,
            evaluation.ExpectedCount,
            evaluation.PresentCount,
            evaluation.CompletenessPercentage,
            evaluation.PresentArtifacts,
            evaluation.MissingArtifacts,
            items,
            _clock.UtcNow);
    }

    public async Task<EssentialDocumentSignatureEvidence?> GetVersionSignatureEvidenceAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || documentId == Guid.Empty)
        {
            return null;
        }

        AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            return null;
        }

        string resolvedName = record.ArtifactName
            ?? (DiaTmfTaxonomy.TryResolveByCode(record.TmfZoneCode, out DiaTmfArtifactDefinition? def) && def is not null
                ? def.ArtifactName
                : record.Title);

        bool isSigned = IsVerifiedSigned(record);

        return new EssentialDocumentSignatureEvidence(
            record.Id,
            record.TmfZoneCode,
            resolvedName,
            record.VersionIndex,
            record.Status,
            record.Sha256Digest,
            record.AuditBlockHash,
            isSigned,
            record.Signer,
            record.SignedAtUtc,
            record.SignatureReceiptId,
            record.SignatureManifestation,
            record.FiledAtUtc);
    }

    private static EssentialDocumentDescriptor MapToDescriptor(AtlasEssentialDocumentRecord record) =>
        new(
            record.Id,
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.TmfZoneCode,
            record.Title,
            record.FileName,
            record.ContentType,
            record.SizeBytes,
            record.Sha256Digest,
            record.StorageKey,
            record.AuditBlockHash,
            record.FiledAtUtc,
            record.TmfZone,
            record.TmfSection,
            record.ArtifactName,
            record.Status,
            record.VersionIndex,
            record.Signer,
            record.SignedAtUtc,
            record.SignatureReceiptId,
            record.SignatureManifestation);

    private static bool IsVerifiedSigned(AtlasEssentialDocumentRecord record) =>
        !string.IsNullOrWhiteSpace(record.Signer)
        && record.SignedAtUtc.HasValue
        && !string.IsNullOrWhiteSpace(record.SignatureReceiptId);

    private static void ValidateUploadHasNoClientSignatureOrApprovalAssertion(EssentialDocumentFilingRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Signer)
            || request.SignedAtUtc.HasValue
            || !string.IsNullOrWhiteSpace(request.SignatureReceiptId)
            || !string.IsNullOrWhiteSpace(request.SignatureManifestation))
        {
            throw new AtlasClientSignatureAssertionException(
                "Client-supplied 21 CFR Part 11 signature fields are forbidden on document upload; execute server-verified sign-off via POST /api/v1/atlas/documents/{documentId}/sign-off.");
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            string normalizedStatus = request.Status.Trim().ToUpperInvariant();
            if (!string.Equals(normalizedStatus, "DRAFT", StringComparison.Ordinal)
                && !string.Equals(normalizedStatus, "PENDING_QC", StringComparison.Ordinal))
            {
                throw new AtlasClientSignatureAssertionException(
                    $"Client-asserted status '{normalizedStatus}' is forbidden on document upload; initial status must be DRAFT or PENDING_QC.");
            }
        }
    }

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target document tenant.");
        }
    }
}
