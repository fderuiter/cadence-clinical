using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

using Cadence.Security;

using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.IO.Buffer;

namespace Cadence.Deid;

public partial class DicomDeidentifier
{
    public DicomDeidResult Deidentify(
        byte[] dicomBytes,
        string subjectId,
        string siteId,
        string studyId,
        DateTimeOffset deidentifiedAt,
        int dateShiftDays = 0,
        bool applyPixelMask = true,
        List<PixelMaskBoundingBox>? customPixelMasks = null,
        string operatorIdentity = "cadence.imaging.pipeline")
    {
        ArgumentNullException.ThrowIfNull(dicomBytes);
        ValidateScopeIdentifiers(subjectId, siteId, studyId);

        string sourceSha256 = Convert.ToHexStringLower(SHA256.HashData(dicomBytes));

        using var inStream = new MemoryStream(dicomBytes);
        var dicomFile = DicomFile.Open(inStream, FileReadOption.ReadAll);

        var scrubbed = ScrubHeadersAndExtractGeometry(
            dicomFile,
            subjectId: subjectId,
            siteId: siteId,
            studyId: studyId,
            dateShiftDays: dateShiftDays);

        var appliedMasks = applyPixelMask
            ? MaskBurnedInPixels(dicomFile.Dataset, customPixelMasks, autoDetectHeaders: true)
            : [];

        using var outStream = new MemoryStream();
        dicomFile.Save(outStream);
        byte[] outBytes = outStream.ToArray();

        string targetSha256 = Convert.ToHexStringLower(SHA256.HashData(outBytes));

        var cert = new DicomDeidCertificate
        {
            SourceSha256 = sourceSha256,
            TargetSha256 = targetSha256,
            StudyId = studyId,
            SiteId = siteId,
            SubjectId = subjectId,
            OriginalStudyInstanceUidHash = scrubbed.OriginalStudyUidHash,
            OriginalSopInstanceUidHash = scrubbed.OriginalSopUidHash,
            AnonymizedStudyInstanceUid = scrubbed.AnonymizedStudyUid,
            AnonymizedSopInstanceUid = scrubbed.AnonymizedSopUid,
            ScrubbedTagsCount = scrubbed.ScrubbedTags.Count,
            ScrubbedTags = scrubbed.ScrubbedTags,
            PixelMaskApplied = appliedMasks.Count > 0,
            PixelMasks = appliedMasks,
            OperatorIdentity = operatorIdentity,
            Timestamp = deidentifiedAt.UtcDateTime.ToString("o")
        };

        var certPayload = CreateCertPayloadWithoutSignature(cert);
        cert.Signature = SignPayload(certPayload);

        return new DicomDeidResult(
            DeidentifiedBytes: outBytes,
            Certificate: cert,
            AnonymizedStudyUid: scrubbed.AnonymizedStudyUid,
            AnonymizedSeriesUid: scrubbed.AnonymizedSeriesUid,
            AnonymizedSopUid: scrubbed.AnonymizedSopUid,
            Modality: scrubbed.Modality,
            Rows: scrubbed.Rows,
            Columns: scrubbed.Columns,
            BitsAllocated: scrubbed.BitsAllocated,
            PixelSpacing: scrubbed.PixelSpacing,
            SliceThickness: scrubbed.SliceThickness,
            SliceLocation: scrubbed.SliceLocation,
            WindowCenter: scrubbed.WindowCenter,
            WindowWidth: scrubbed.WindowWidth
        );
    }

    /// <summary>
    /// Scrubs PHI tags, shifts dates, masks burned-in pixels, and computes source/target SHA-256 digests and
    /// de-identified byte length from <paramref name="dicomStream"/> without retaining output DICOM buffers.
    /// </summary>
    public DicomSliceDeidResult DeidentifySlice(
        Stream dicomStream,
        string subjectId,
        string siteId,
        string studyId,
        int dateShiftDays = 0,
        bool applyPixelMask = true,
        List<PixelMaskBoundingBox>? customPixelMasks = null)
    {
        ArgumentNullException.ThrowIfNull(dicomStream);
        ValidateScopeIdentifiers(subjectId, siteId, studyId);

        var (pooledInput, sourceSha256) = PooledBlockStream.CopyAndHash(dicomStream);
        try
        {
            return DeidentifyPreloadedSlice(
                pooledInput,
                sourceSha256: sourceSha256,
                subjectId: subjectId,
                siteId: siteId,
                studyId: studyId,
                dateShiftDays: dateShiftDays,
                applyPixelMask: applyPixelMask,
                customPixelMasks: customPixelMasks);
        }
        finally
        {
            pooledInput.Dispose();
        }
    }

    /// <summary>
    /// Scrubs PHI tags, shifts dates, masks burned-in pixels, and computes the target SHA-256 digest and byte length
    /// over a preloaded <see cref="PooledBlockStream"/> with known <paramref name="sourceSha256"/> without retaining output buffers.
    /// </summary>
    public DicomSliceDeidResult DeidentifyPreloadedSlice(
        PooledBlockStream preloadedStream,
        string sourceSha256,
        string subjectId,
        string siteId,
        string studyId,
        int dateShiftDays = 0,
        bool applyPixelMask = true,
        List<PixelMaskBoundingBox>? customPixelMasks = null)
    {
        ArgumentNullException.ThrowIfNull(preloadedStream);
        ArgumentNullException.ThrowIfNull(sourceSha256);
        ValidateScopeIdentifiers(subjectId, siteId, studyId);

        preloadedStream.Position = 0;
        var dicomFile = DicomFile.Open(preloadedStream, FileReadOption.ReadLargeOnDemand, PooledBlockStream.DefaultBlockSize);

        var scrubbed = ScrubHeadersAndExtractGeometry(
            dicomFile,
            subjectId: subjectId,
            siteId: siteId,
            studyId: studyId,
            dateShiftDays: dateShiftDays);

        PooledBlockStream? maskedPixelStream = null;
        try
        {
            var appliedMasks = applyPixelMask
                ? MaskBurnedInPixelsPooled(dicomFile.Dataset, customPixelMasks, autoDetectHeaders: true, out maskedPixelStream)
                : [];

            using var hashingSink = new HashingCountingWriteStream();
            dicomFile.Save(hashingSink);
            string targetSha256 = hashingSink.CompleteHashHex();

            return new DicomSliceDeidResult(
                SourceSha256: sourceSha256,
                TargetSha256: targetSha256,
                DeidentifiedSizeBytes: hashingSink.BytesWritten,
                OriginalStudyInstanceUidHash: scrubbed.OriginalStudyUidHash,
                OriginalSopInstanceUidHash: scrubbed.OriginalSopUidHash,
                AnonymizedStudyUid: scrubbed.AnonymizedStudyUid,
                AnonymizedSeriesUid: scrubbed.AnonymizedSeriesUid,
                AnonymizedSopUid: scrubbed.AnonymizedSopUid,
                Modality: scrubbed.Modality,
                Rows: scrubbed.Rows,
                Columns: scrubbed.Columns,
                BitsAllocated: scrubbed.BitsAllocated,
                PixelSpacing: scrubbed.PixelSpacing,
                SliceThickness: scrubbed.SliceThickness,
                SliceLocation: scrubbed.SliceLocation,
                WindowCenter: scrubbed.WindowCenter,
                WindowWidth: scrubbed.WindowWidth,
                ScrubbedTagsCount: scrubbed.ScrubbedTags.Count,
                ScrubbedTags: scrubbed.ScrubbedTags,
                PixelMaskApplied: appliedMasks.Count > 0,
                PixelMasks: appliedMasks);
        }
        finally
        {
            maskedPixelStream?.Dispose();
        }
    }

    private static void ValidateScopeIdentifiers(string subjectId, string siteId, string studyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(siteId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studyId);
    }

    private static string BuildScopeSalt(string studyId, string siteId, string subjectId) =>
        $"{studyId.Length}:{studyId}:{siteId.Length}:{siteId}:{subjectId.Length}:{subjectId}";

    private ScrubbedDatasetSummary ScrubHeadersAndExtractGeometry(
        DicomFile dicomFile,
        string subjectId,
        string siteId,
        string studyId,
        int dateShiftDays)
    {
        ValidateScopeIdentifiers(subjectId, siteId, studyId);

        var dataset = dicomFile.Dataset;
        var scrubbedTags = new HashSet<string>(StringComparer.Ordinal);

        string origStudyUid = dataset.GetSingleValueOrDefault(DicomTag.StudyInstanceUID, Guid.NewGuid().ToString());
        string origSeriesUid = dataset.GetSingleValueOrDefault(DicomTag.SeriesInstanceUID, Guid.NewGuid().ToString());
        string origSopUid = dataset.GetSingleValueOrDefault(DicomTag.SOPInstanceUID, Guid.NewGuid().ToString());
        string origForUid = dataset.GetSingleValueOrDefault(DicomTag.FrameOfReferenceUID, "");

        string origStudyHash = HashOriginalUid(origStudyUid);
        string origSopHash = HashOriginalUid(origSopUid);

        string scopeSalt = BuildScopeSalt(studyId, siteId, subjectId);
        string newStudyUid = GenerateUid(origStudyUid, $"study:{scopeSalt}");
        string newSeriesUid = GenerateUid(origSeriesUid, $"series:{scopeSalt}");
        string newSopUid = GenerateUid(origSopUid, $"sop:{scopeSalt}");

        dataset.AddOrUpdate(DicomTag.StudyInstanceUID, newStudyUid);
        dataset.AddOrUpdate(DicomTag.SeriesInstanceUID, newSeriesUid);
        dataset.AddOrUpdate(DicomTag.SOPInstanceUID, newSopUid);

        if (!string.IsNullOrEmpty(origForUid))
        {
            dataset.AddOrUpdate(DicomTag.FrameOfReferenceUID, GenerateUid(origForUid, $"for:{scopeSalt}"));
        }

        if (dicomFile.FileMetaInfo != null)
        {
            dicomFile.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Parse(newSopUid);
        }

        scrubbedTags.Add("StudyInstanceUID");
        scrubbedTags.Add("SeriesInstanceUID");
        scrubbedTags.Add("SOPInstanceUID");

        foreach (var tag in TagsToRemove.Where(dataset.Contains))
        {
            dataset.Remove(tag);
            scrubbedTags.Add(tag.DictionaryEntry.Keyword);
        }

        dataset.Remove(d => d.Tag.IsPrivate);
        scrubbedTags.Add("PrivateTagsGroup");

        if (dateShiftDays != 0)
        {
            foreach (var dTag in DateTags.Where(dataset.Contains))
            {
                string val = dataset.GetSingleValueOrDefault(dTag, "");
                string shiftedVal = ShiftDicomDate(val, dateShiftDays);
                dataset.AddOrUpdate(dTag, shiftedVal);
                scrubbedTags.Add(dTag.DictionaryEntry.Keyword);
            }
        }

        foreach (var tTag in TimeTags.Where(dataset.Contains))
        {
            dataset.AddOrUpdate(tTag, "000000.000000");
            scrubbedTags.Add(tTag.DictionaryEntry.Keyword);
        }

        dataset.AddOrUpdate(DicomTag.PatientID, subjectId);
        dataset.AddOrUpdate(DicomTag.PatientName, $"SUBJ^{subjectId}");
        dataset.AddOrUpdate(DicomTag.InstitutionName, siteId);
        dataset.AddOrUpdate(DicomTag.StudyID, studyId);
        dataset.AddOrUpdate(DicomTag.ClinicalTrialSponsorName, "Cadence Clinical");
        dataset.AddOrUpdate(DicomTag.ClinicalTrialProtocolID, studyId);
        dataset.AddOrUpdate(DicomTag.ClinicalTrialSiteID, siteId);
        dataset.AddOrUpdate(DicomTag.ClinicalTrialSubjectID, subjectId);
        dataset.AddOrUpdate(DicomTag.PatientIdentityRemoved, "YES");
        dataset.AddOrUpdate(DicomTag.DeidentificationMethod, "Cadence Clinical HIPAA Safe Harbor + DICOM PS 3.15 Annex E");

        scrubbedTags.Add("PatientID");
        scrubbedTags.Add("PatientName");
        scrubbedTags.Add("InstitutionName");
        scrubbedTags.Add("ClinicalTrialProtocolID");
        scrubbedTags.Add("ClinicalTrialSiteID");
        scrubbedTags.Add("ClinicalTrialSubjectID");

        string modality = dataset.GetSingleValueOrDefault(DicomTag.Modality, "OT").ToUpperInvariant();
        int rows = dataset.GetSingleValueOrDefault(DicomTag.Rows, (ushort)0);
        int cols = dataset.GetSingleValueOrDefault(DicomTag.Columns, (ushort)0);
        int bitsAllocated = dataset.GetSingleValueOrDefault(DicomTag.BitsAllocated, (ushort)16);

        var pixelSpacing = new List<double>();
        if (dataset.Contains(DicomTag.PixelSpacing))
        {
            try
            {
                var spacingVals = dataset.GetValues<double>(DicomTag.PixelSpacing);
                if (spacingVals != null)
                {
                    pixelSpacing.AddRange(spacingVals);
                }
            }
            catch
            {
                // Suppress parse failure on malformed DICOM header elements
            }
        }

        double? sliceThickness = dataset.Contains(DicomTag.SliceThickness) ? dataset.GetSingleValueOrDefault<double>(DicomTag.SliceThickness, 0.0) : null;
        double? sliceLocation = dataset.Contains(DicomTag.SliceLocation) ? dataset.GetSingleValueOrDefault<double>(DicomTag.SliceLocation, 0.0) : null;
        double? windowCenter = dataset.Contains(DicomTag.WindowCenter) ? dataset.GetSingleValueOrDefault<double>(DicomTag.WindowCenter, 0.0) : null;
        double? windowWidth = dataset.Contains(DicomTag.WindowWidth) ? dataset.GetSingleValueOrDefault<double>(DicomTag.WindowWidth, 0.0) : null;

        var orderedScrubbedTags = scrubbedTags.OrderBy(x => x, StringComparer.Ordinal).ToList();

        return new ScrubbedDatasetSummary(
            OriginalStudyUidHash: origStudyHash,
            OriginalSopUidHash: origSopHash,
            AnonymizedStudyUid: newStudyUid,
            AnonymizedSeriesUid: newSeriesUid,
            AnonymizedSopUid: newSopUid,
            Modality: modality,
            Rows: rows,
            Columns: cols,
            BitsAllocated: bitsAllocated,
            PixelSpacing: pixelSpacing,
            SliceThickness: sliceThickness,
            SliceLocation: sliceLocation,
            WindowCenter: windowCenter,
            WindowWidth: windowWidth,
            ScrubbedTags: orderedScrubbedTags);
    }

    private sealed record ScrubbedDatasetSummary(
        string OriginalStudyUidHash,
        string OriginalSopUidHash,
        string AnonymizedStudyUid,
        string AnonymizedSeriesUid,
        string AnonymizedSopUid,
        string Modality,
        int Rows,
        int Columns,
        int BitsAllocated,
        List<double> PixelSpacing,
        double? SliceThickness,
        double? SliceLocation,
        double? WindowCenter,
        double? WindowWidth,
        List<string> ScrubbedTags);

    private static object CreateCertPayloadWithoutSignature(DicomDeidCertificate cert)
    {
        return new Dictionary<string, object?>
        {
            ["certificate_id"] = cert.CertificateId,
            ["source_sha256"] = cert.SourceSha256,
            ["target_sha256"] = cert.TargetSha256,
            ["study_id"] = cert.StudyId,
            ["site_id"] = cert.SiteId,
            ["subject_id"] = cert.SubjectId,
            ["original_study_instance_uid_hash"] = cert.OriginalStudyInstanceUidHash,
            ["original_sop_instance_uid_hash"] = cert.OriginalSopInstanceUidHash,
            ["anonymized_study_instance_uid"] = cert.AnonymizedStudyInstanceUid,
            ["anonymized_sop_instance_uid"] = cert.AnonymizedSopInstanceUid,
            ["scrubbed_tags_count"] = cert.ScrubbedTagsCount,
            ["scrubbed_tags"] = cert.ScrubbedTags,
            ["pixel_mask_applied"] = cert.PixelMaskApplied,
            ["pixel_masks"] = cert.PixelMasks,
            ["operator_identity"] = cert.OperatorIdentity,
            ["timestamp"] = cert.Timestamp
        };
    }

    public bool VerifyCertificate(DicomDeidCertificate cert)
    {
        if (cert == null || string.IsNullOrWhiteSpace(cert.Signature))
        {
            return false;
        }

        return VerifyPayload(CreateCertPayloadWithoutSignature(cert), cert.Signature);
    }
}
