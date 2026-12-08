using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Cadence.Apps.Imaging.Domain;
using Cadence.Apps.Imaging.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Deid;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Apps.Imaging.Services;

public interface IDicomIngestionService
{
    Task<IngestionResult> IngestInstanceAsync(
        byte[] dicomBytes,
        string subjectId,
        string siteId,
        string studyId,
        string? operatorIdentity,
        CancellationToken cancellationToken = default);

    Task<BatchIngestionResult> IngestBatchAsync(
        BatchIngestionRequest request,
        CancellationToken cancellationToken = default);
}

public record IngestionResult(
    string StudyEnvelopeId,
    string CertificateId,
    string AnonymizedStudyUid,
    string AnonymizedSeriesUid,
    string AnonymizedSopUid,
    string Modality,
    int Rows,
    int Columns,
    int BitsAllocated,
    bool PixelMaskApplied,
    string Signature);

public record BatchFileItem(string FileName, byte[] Content);

public sealed record BatchStreamItem(
    string FileName,
    Stream ContentStream,
    bool? IsZipHint = null);

public record BatchIngestionRequest(
    IReadOnlyList<BatchFileItem> Files,
    string SubjectId,
    string SiteId,
    string StudyId,
    string? TimepointName = null,
    string? OperatorIdentity = "cadence.imaging.pipeline")
{
    public IAsyncEnumerable<BatchStreamItem>? StreamFiles { get; init; }
}

public record SeriesIngestionSummary(
    string SeriesEnvelopeId,
    string AnonymizedSeriesUid,
    string Modality,
    int InstanceCount);

public record BatchIngestionResult(
    string StudyEnvelopeId,
    string CertificateId,
    string AnonymizedStudyUid,
    int TotalFilesReceived,
    int IngestedSliceCount,
    int SkippedNonDicomCount,
    IReadOnlyList<string> SkippedNonDicomFiles,
    IReadOnlyList<SeriesIngestionSummary> SeriesSummary,
    BatchDeidentificationManifest Manifest,
    string Signature);

public sealed partial class DicomIngestionService : IDicomIngestionService
{
    public const long MaxFrameSizeBytes = 64L * 1024 * 1024; // 64 MiB

    private readonly ImagingDbContext _dbContext;
    private readonly IClock _clock;
    private readonly DicomDeidentifier _deidentifier;
    private readonly BatchArchiveQuotas _quotas;

    /// <summary>
    /// Creates the service. <paramref name="deidentifier"/> carries the configured signing and pseudonymization keys
    /// (<c>AddImagingDeidentification</c>, #5399); certificates and batch manifests are signed with it.
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public DicomIngestionService(ImagingDbContext dbContext, DicomDeidentifier deidentifier, IClock? clock = null)
        : this(dbContext, deidentifier, clock, quotas: null)
    {
    }

    public DicomIngestionService(
        ImagingDbContext dbContext,
        DicomDeidentifier deidentifier,
        IClock? clock,
        BatchArchiveQuotas? quotas)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _deidentifier = deidentifier ?? throw new ArgumentNullException(nameof(deidentifier));
        _clock = clock ?? SystemClock.Instance;
        _quotas = quotas ?? BatchArchiveQuotas.Default;
    }

    public static void ValidateFrameDimensions(int rows, int columns, int bitsAllocated = 16)
    {
        if (rows <= 0 || columns <= 0)
        {
            throw new DicomInvalidDimensionsException(
                $"DICOM Rows and Columns must be positive (got {rows}x{columns}).");
        }

        if (bitsAllocated <= 0 || bitsAllocated > 64)
        {
            throw new DicomInvalidDimensionsException(
                $"DICOM BitsAllocated ({bitsAllocated}) must be between 1 and 64.");
        }

        long bytesPerPixel = Math.Max(2L, (bitsAllocated + 7L) / 8L);
        long pixelCount = (long)rows * columns;
        if (pixelCount <= 0 || pixelCount > MaxFrameSizeBytes / bytesPerPixel)
        {
            long frameBytes = pixelCount > long.MaxValue / bytesPerPixel
                ? long.MaxValue
                : pixelCount * bytesPerPixel;
            throw new DicomInvalidDimensionsException(
                $"DICOM frame buffer ({rows}x{columns}, {frameBytes} bytes) exceeds maximum {MaxFrameSizeBytes} byte (64 MB) limit.");
        }
    }

    public async Task<IngestionResult> IngestInstanceAsync(
        byte[] dicomBytes,
        string subjectId,
        string siteId,
        string studyId,
        string? operatorIdentity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dicomBytes);
        if (dicomBytes.Length == 0)
        {
            throw new ArgumentException("DICOM payload cannot be empty.", nameof(dicomBytes));
        }

        if (dicomBytes.Length > _quotas.MaxEntryUncompressedBytes)
        {
            throw new BatchPayloadTooLargeException(
                $"DICOM instance payload ({dicomBytes.Length} bytes) exceeds maximum {_quotas.MaxEntryUncompressedBytes} byte limit.");
        }

        ValidateScopeIdentifiers(subjectId, siteId, studyId);
        string opIdentity = string.IsNullOrWhiteSpace(operatorIdentity) ? "cadence.imaging.pipeline" : operatorIdentity;

        DateTimeOffset now = _clock.UtcNow;

        // Execute automated C# de-identification (50+ tags, date shift, pixel masking, certificate signing)
        var deidResult = _deidentifier.Deidentify(
            dicomBytes,
            subjectId: subjectId,
            siteId: siteId,
            studyId: studyId,
            deidentifiedAt: now,
            applyPixelMask: true,
            operatorIdentity: opIdentity);

        ValidateFrameDimensions(deidResult.Rows, deidResult.Columns, deidResult.BitsAllocated);

        // Fetch or create Study Envelope and verify ownership against (studyId, siteId, subjectId)
        var studyEnvelope = await _dbContext.ImagingStudyEnvelopes
            .FirstOrDefaultAsync(s => s.StudyInstanceUid == deidResult.AnonymizedStudyUid, cancellationToken)
            .ConfigureAwait(false);

        if (studyEnvelope != null)
        {
            EnsureStudyEnvelopeOwnership(studyEnvelope, studyId, siteId, subjectId);
        }

        var existingSopStudyOwner = await (
                from inst in _dbContext.ImagingInstanceEnvelopes
                join series in _dbContext.ImagingSeriesEnvelopes on inst.SeriesEnvelopeId equals series.Id
                join study in _dbContext.ImagingStudyEnvelopes on series.StudyEnvelopeId equals study.Id
                where inst.SopInstanceUid == deidResult.AnonymizedSopUid
                select new { study.StudyId, study.SiteId, study.SubjectId })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existingSopStudyOwner != null
            && !IsMatchingScope(existingSopStudyOwner.StudyId, existingSopStudyOwner.SiteId, existingSopStudyOwner.SubjectId, studyId, siteId, subjectId))
        {
            throw new InvalidOperationException("Existing imaging instance envelope ownership does not match the requested study, site, and subject.");
        }

        var certEntity = new DeidentificationCertificate
        {
            // The stored id is the signed certificate_id, so GET /certificates/{id} can verify the signature.
            Id = deidResult.Certificate.CertificateId,
            SourceSha256 = deidResult.Certificate.SourceSha256,
            TargetSha256 = deidResult.Certificate.TargetSha256,
            StudyId = studyId,
            SiteId = siteId,
            SubjectId = subjectId,
            OriginalStudyInstanceUidHash = deidResult.Certificate.OriginalStudyInstanceUidHash,
            OriginalSopInstanceUidHash = deidResult.Certificate.OriginalSopInstanceUidHash,
            AnonymizedStudyInstanceUid = deidResult.AnonymizedStudyUid,
            AnonymizedSopInstanceUid = deidResult.AnonymizedSopUid,
            ScrubbedTagsCount = deidResult.Certificate.ScrubbedTagsCount,
            ScrubbedTagsJson = JsonSerializer.Serialize(deidResult.Certificate.ScrubbedTags),
            PixelMaskApplied = deidResult.Certificate.PixelMaskApplied,
            PixelMasksJson = JsonSerializer.Serialize(deidResult.Certificate.PixelMasks),
            OperatorIdentity = opIdentity,
            Timestamp = deidResult.Certificate.Timestamp,
            Signature = deidResult.Certificate.Signature ?? string.Empty,
            CreatedAt = now
        };

        _dbContext.DeidentificationCertificates.Add(certEntity);

        bool isNewStudyEnvelope = studyEnvelope == null;
        if (studyEnvelope == null)
        {
            studyEnvelope = new ImagingStudyEnvelope
            {
                Id = Guid.NewGuid().ToString(),
                StudyInstanceUid = deidResult.AnonymizedStudyUid,
                StudyId = studyId,
                SiteId = siteId,
                SubjectId = subjectId,
                ModalitiesJson = JsonSerializer.Serialize(new[] { deidResult.Modality }),
                StudyDate = now.ToString("yyyyMMdd"),
                StudyDescription = "Anonymized Clinical Trial DICOM Study",
                SeriesCount = 1,
                InstanceCount = 1,
                Status = "STORED",
                AdjudicationStatus = "UNASSIGNED",
                CreatedAt = now,
                CreatedBy = opIdentity,
                UpdatedAt = now,
                VersionIndex = 1
            };
            _dbContext.ImagingStudyEnvelopes.Add(studyEnvelope);
        }
        else
        {
            studyEnvelope.InstanceCount++;
            if (!string.IsNullOrEmpty(deidResult.Modality))
            {
                var existingModalities = JsonSerializer.Deserialize<List<string>>(studyEnvelope.ModalitiesJson) ?? [];
                if (!existingModalities.Contains(deidResult.Modality, StringComparer.Ordinal))
                {
                    existingModalities.Add(deidResult.Modality);
                    studyEnvelope.ModalitiesJson = JsonSerializer.Serialize(existingModalities);
                }
            }

            studyEnvelope.UpdatedAt = now;
        }

        certEntity.StudyEnvelopeId = studyEnvelope.Id;

        // Fetch or create Series Envelope
        var seriesEnvelope = await _dbContext.ImagingSeriesEnvelopes
            .FirstOrDefaultAsync(s => s.StudyEnvelopeId == studyEnvelope.Id && s.SeriesInstanceUid == deidResult.AnonymizedSeriesUid, cancellationToken)
            .ConfigureAwait(false);

        if (seriesEnvelope == null)
        {
            if (!isNewStudyEnvelope)
            {
                studyEnvelope.SeriesCount++;
            }

            seriesEnvelope = new ImagingSeriesEnvelope
            {
                Id = Guid.NewGuid().ToString(),
                StudyEnvelopeId = studyEnvelope.Id,
                SeriesInstanceUid = deidResult.AnonymizedSeriesUid,
                SeriesNumber = studyEnvelope.SeriesCount,
                Modality = deidResult.Modality,
                SeriesDescription = $"{deidResult.Modality} Series",
                InstanceCount = 1
            };
            _dbContext.ImagingSeriesEnvelopes.Add(seriesEnvelope);
        }
        else
        {
            seriesEnvelope.InstanceCount++;
        }

        // Create Instance Envelope
        var instanceEnvelope = new ImagingInstanceEnvelope
        {
            Id = Guid.NewGuid().ToString(),
            SeriesEnvelopeId = seriesEnvelope.Id,
            SopInstanceUid = deidResult.AnonymizedSopUid,
            SopClassUid = "1.2.840.10008.5.1.4.1.1.2", // CT Image Storage default - deid-ignore
            InstanceNumber = seriesEnvelope.InstanceCount,
            Rows = deidResult.Rows,
            Columns = deidResult.Columns,
            BitsAllocated = deidResult.BitsAllocated,
            PixelSpacingJson = JsonSerializer.Serialize(deidResult.PixelSpacing),
            SliceThickness = deidResult.SliceThickness,
            SliceLocation = deidResult.SliceLocation,
            WindowCenter = deidResult.WindowCenter,
            WindowWidth = deidResult.WindowWidth,
            ObjectKey = $"dicom/{studyEnvelope.Id}/{seriesEnvelope.Id}/{deidResult.AnonymizedSopUid}.dcm",
            ChecksumSha256 = deidResult.Certificate.TargetSha256,
            SizeBytes = deidResult.DeidentifiedBytes.Length,
            BurnedInPhiMasked = deidResult.Certificate.PixelMaskApplied,
            CertificateId = certEntity.Id
        };

        _dbContext.ImagingInstanceEnvelopes.Add(instanceEnvelope);

        await _dbContext.PersistAuditedChangesAsync(
            _ => Task.FromResult(true),
            cancellationToken).ConfigureAwait(false);

        return new IngestionResult(
            StudyEnvelopeId: studyEnvelope.Id,
            CertificateId: certEntity.Id,
            AnonymizedStudyUid: deidResult.AnonymizedStudyUid,
            AnonymizedSeriesUid: deidResult.AnonymizedSeriesUid,
            AnonymizedSopUid: deidResult.AnonymizedSopUid,
            Modality: deidResult.Modality,
            Rows: deidResult.Rows,
            Columns: deidResult.Columns,
            BitsAllocated: deidResult.BitsAllocated,
            PixelMaskApplied: deidResult.Certificate.PixelMaskApplied,
            Signature: certEntity.Signature);
    }
}
