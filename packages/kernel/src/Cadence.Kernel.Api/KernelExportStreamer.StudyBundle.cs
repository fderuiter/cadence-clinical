using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Security.Exports;

namespace Cadence.Kernel.Api;

internal static partial class KernelExportStreamer
{
    public static async Task<KernelHiddenContentResponse> WriteStudyBundleZipAsync(
        Stream destination,
        ProjectedStudyExport export,
        StudyExportFormat format,
        string requestedBy,
        IReadOnlyList<KernelCasebookResponse> archiveCasebooks,
        CancellationToken cancellationToken,
        IProtectedExportSigner? exportSigner = null,
        string disclosure = "blinded",
        bool embedManifestSignature = true)
    {
        var entryTimestamp = NormalizeZipTimestamp(export.GeneratedAt);
        var manifestFiles = new List<BundleManifestFileEntry>();
        var manifestCasebooks = new List<BundleManifestCasebookEntry>();
        var combinedHiddenReasons = new HashSet<string>(export.Hidden.Reasons, StringComparer.Ordinal);

        var orderedHiddenReasons = new List<string>();
        using (var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
        {
            await AddZipEntryAsync(
                archive,
                "data/observations.csv",
                "text/csv",
                entryTimestamp,
                manifestFiles,
                (stream, ct) => WriteStudyCsvAsync(stream, export, ct),
                cancellationToken).ConfigureAwait(false);

            await AddZipEntryAsync(
                archive,
                "data/dataset.json",
                "application/json",
                entryTimestamp,
                manifestFiles,
                (stream, ct) => WriteStudyDatasetJsonAsync(stream, export, ct),
                cancellationToken).ConfigureAwait(false);

            await AddZipEntryAsync(
                archive,
                "metadata/study.odm.xml",
                "application/xml",
                entryTimestamp,
                manifestFiles,
                (stream, ct) => WriteStudyOdmXmlAsync(stream, export, ct),
                cancellationToken).ConfigureAwait(false);

            var collectionGroups = BuildCollectionTables(export);
            foreach (var table in collectionGroups)
            {
                var tablePath = $"data/collection_{table.TableName}.csv";
                var tableExport = export with { Rows = table.Rows };
                await AddZipEntryAsync(
                    archive,
                    tablePath,
                    "text/csv",
                    entryTimestamp,
                    manifestFiles,
                    (stream, ct) => WriteStudyCsvAsync(stream, tableExport, ct),
                    cancellationToken).ConfigureAwait(false);
            }

            if (format is StudyExportFormat.SasBundle or StudyExportFormat.StudyArchive)
            {
                var sasScript = BuildSasSyntaxScript(export, collectionGroups);
                await AddZipUtf8EntryAsync(
                    archive,
                    "syntax/load_study.sas",
                    "text/x-sas",
                    sasScript,
                    entryTimestamp,
                    manifestFiles,
                    cancellationToken).ConfigureAwait(false);
            }

            if (format is StudyExportFormat.RBundle or StudyExportFormat.StudyArchive)
            {
                var rScript = BuildRSyntaxScript(export, collectionGroups);
                await AddZipUtf8EntryAsync(
                    archive,
                    "syntax/load_study.R",
                    "text/x-r",
                    rScript,
                    entryTimestamp,
                    manifestFiles,
                    cancellationToken).ConfigureAwait(false);
            }

            if (format == StudyExportFormat.StudyArchive)
            {
                var maskedLocks = BuildMaskedStudyLocks(export);
                combinedHiddenReasons.UnionWith(maskedLocks.Hidden.Reasons);
                await AddZipEntryAsync(
                    archive,
                    "locks/locks.json",
                    "application/json",
                    entryTimestamp,
                    manifestFiles,
                    (stream, ct) => JsonSerializer.SerializeAsync(stream, maskedLocks, CasebookJsonOptions, ct),
                    cancellationToken).ConfigureAwait(false);

                var (auditEntries, hiddenAuditReasons) = BuildMaskedAuditTrail(export);
                foreach (var reason in hiddenAuditReasons)
                {
                    combinedHiddenReasons.Add(reason.ToString());
                }

                var auditPayload = new BundleAuditTrailPayload(
                    Hidden: KernelHiddenContentResponse.FromReasons(hiddenAuditReasons),
                    Entries: auditEntries);

                await AddZipEntryAsync(
                    archive,
                    "audit/audit_trail.json",
                    "application/json",
                    entryTimestamp,
                    manifestFiles,
                    (stream, ct) => JsonSerializer.SerializeAsync(stream, auditPayload, CasebookJsonOptions, ct),
                    cancellationToken).ConfigureAwait(false);

                var usedSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var maskedCounter = 0;
                foreach (var casebook in archiveCasebooks)
                {
                    string slug;
                    if (casebook.Masked)
                    {
                        maskedCounter++;
                        slug = $"masked-{maskedCounter.ToString("D3", CultureInfo.InvariantCulture)}";
                    }
                    else
                    {
                        var baseSlug = $"{SanitizeBundleToken(casebook.SiteCode)}-{SanitizeBundleToken(casebook.SubjectCode)}";
                        slug = baseSlug;
                        var suffix = 2;
                        while (!usedSlugs.Add(slug))
                        {
                            slug = $"{baseSlug}-{suffix.ToString(CultureInfo.InvariantCulture)}";
                            suffix++;
                        }
                    }

                    var pdfPath = $"casebooks/{slug}.casebook.pdf";
                    var odmPath = $"casebooks/{slug}.casebook.odm.xml";

                    var pdfDigest = await AddZipEntryAsync(
                        archive,
                        pdfPath,
                        "application/pdf",
                        entryTimestamp,
                        manifestFiles,
                        (stream, ct) => WriteCasebookPdfAsync(stream, casebook, ct),
                        cancellationToken).ConfigureAwait(false);

                    var odmDigest = await AddZipEntryAsync(
                        archive,
                        odmPath,
                        "application/xml",
                        entryTimestamp,
                        manifestFiles,
                        (stream, ct) => WriteCasebookOdmXmlAsync(stream, casebook, ct),
                        cancellationToken).ConfigureAwait(false);

                    manifestCasebooks.Add(new BundleManifestCasebookEntry(
                        EnrollmentRef: casebook.EnrollmentRef,
                        SiteCode: casebook.SiteCode,
                        SubjectCode: casebook.SubjectCode,
                        Masked: casebook.Masked,
                        Mask: casebook.Mask,
                        CasebookDigestSha256: casebook.CasebookDigestSha256,
                        PdfPath: pdfPath,
                        PdfSha256: pdfDigest,
                        OdmXmlPath: odmPath,
                        OdmXmlSha256: odmDigest));
                }
            }

            var formatCode = format switch
            {
                StudyExportFormat.SasBundle => "sas_bundle",
                StudyExportFormat.RBundle => "r_bundle",
                _ => "study_archive",
            };

            orderedHiddenReasons.AddRange(combinedHiddenReasons.OrderBy(r => r, StringComparer.Ordinal));
            var manifestHidden = orderedHiddenReasons.Count == 0
                ? KernelHiddenContentResponse.None
                : new KernelHiddenContentResponse(true, orderedHiddenReasons);

            var manifest = new StudyExportBundleManifest(
                Producer: ProducerName,
                Format: formatCode,
                StudyRef: NodeRef.For(export.Snapshot.StudyId).ToString(),
                StudyCode: export.Snapshot.StudyCode,
                StudyTitle: export.Snapshot.StudyTitle,
                LockFilter: export.LockFilter,
                ValidAt: FormatInstant(export.Snapshot.ValidAt),
                KnownAt: FormatInstant(export.Snapshot.KnownAt),
                GeneratedAt: FormatInstant(export.GeneratedAt),
                RequestedBy: requestedBy,
                Hidden: manifestHidden,
                HiddenScopes: new BundleHiddenScopesView(manifestHidden.MoreExist, manifestHidden.Reasons),
                Files: manifestFiles,
                Casebooks: manifestCasebooks);

            byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, CasebookJsonOptions); // deid-ignore
            var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
            manifestEntry.LastWriteTime = entryTimestamp;
            await using (var manifestStream = await manifestEntry.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                await manifestStream.WriteAsync(manifestBytes, cancellationToken).ConfigureAwait(false);
                await manifestStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (embedManifestSignature && exportSigner is not null)
            {
                string manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
                ProtectedExportSignatureEnvelope signatureEnvelope = exportSigner.Sign(new ProtectedExportMetadata(
                    PayloadSha256: manifestSha256,
                    ContentType: "application/json; charset=utf-8",
                    SubjectRef: manifest.StudyRef,
                    GeneratedAtUtc: export.GeneratedAt,
                    ValidAtUtc: export.Snapshot.ValidAt,
                    KnownAtUtc: export.Snapshot.KnownAt,
                    Disclosure: disclosure,
                    HiddenMoreExist: manifestHidden.MoreExist));
                byte[] signatureBytes = ProtectedExportCrypto.SerializeEnvelopeUtf8(signatureEnvelope); // deid-ignore
                var sigEntry = archive.CreateEntry(ProtectedExportCrypto.ManifestSignatureEntryName, CompressionLevel.Optimal);
                sigEntry.LastWriteTime = entryTimestamp;
                await using var sigStream = await sigEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await sigStream.WriteAsync(signatureBytes, cancellationToken).ConfigureAwait(false);
                await sigStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        return orderedHiddenReasons.Count == 0
            ? KernelHiddenContentResponse.None
            : new KernelHiddenContentResponse(true, orderedHiddenReasons);
    }


    private static MaskReason? ResolveLockEntryMask(
        StudyLockEntry entry,
        ProjectedStudyExport export,
        IReadOnlyDictionary<Guid, StudySiteId> enrollmentSiteMap,
        IReadOnlyDictionary<Guid, (EnrollmentId EnrollmentId, StudySiteId StudySiteId)> collectionEnrollmentMap,
        IReadOnlyDictionary<Guid, (EnrollmentId EnrollmentId, StudySiteId StudySiteId, bool IsBlindedTreatment)> obsEnrollmentMap)
    {
        MaskReason? reason = entry.Scope.Kind is NodeKinds.Study or NodeKinds.StudySite or NodeKinds.Enrollment
            ? export.Visibility.Masks.For(entry.Scope)
            : null;
        if (reason is null)
        {
            if (entry.Scope.Kind == NodeKinds.Enrollment && enrollmentSiteMap.TryGetValue(entry.Scope.Id, out var siteId))
            {
                reason = export.Visibility.Masks.For(NodeRef.For(siteId));
            }
            else if (entry.Scope.Kind == NodeKinds.CollectionInstance
                && collectionEnrollmentMap.TryGetValue(entry.Scope.Id, out var colScope))
            {
                reason = export.Visibility.Masks.For(NodeRef.For(colScope.EnrollmentId))
                    ?? export.Visibility.Masks.For(NodeRef.For(colScope.StudySiteId));
            }
            else if (entry.Scope.Kind == NodeKinds.Observation
                && obsEnrollmentMap.TryGetValue(entry.Scope.Id, out var obsScope))
            {
                reason = export.Visibility.Masks.For(NodeRef.For(obsScope.EnrollmentId))
                    ?? export.Visibility.Masks.For(NodeRef.For(obsScope.StudySiteId));
                if (reason is null && (entry.BlindedScope || obsScope.IsBlindedTreatment)
                    && !export.Visibility.UnblindedEnrollments.Contains(obsScope.EnrollmentId))
                {
                    reason = MaskReason.Blinded;
                }
            }
        }

        reason ??= (entry.EnrollmentId is { } eid ? export.Visibility.Masks.For(NodeRef.For(eid)) : null)
            ?? (entry.StudySiteId is { } sid ? export.Visibility.Masks.For(NodeRef.For(sid)) : null);

        if (reason is null
            && entry.BlindedScope
            && (entry.EnrollmentId is null || !export.Visibility.UnblindedEnrollments.Contains(entry.EnrollmentId.Value)))
        {
            reason = MaskReason.Blinded;
        }

        return reason;
    }

    private static (IReadOnlyList<BundleAuditEntryView> Entries, HashSet<MaskReason> HiddenReasons) BuildMaskedAuditTrail(ProjectedStudyExport export)
    {
        var hiddenReasons = new HashSet<MaskReason>();
        var snapshot = export.Snapshot;
        var enrollmentSiteMap = snapshot.Enrollments.ToDictionary(e => e.EnrollmentId.Value, e => e.StudySiteId);
        var collectionEnrollmentMap = snapshot.Collections.ToDictionary(c => c.CollectionInstanceId.Value, c => (c.EnrollmentId, c.StudySiteId));
        var obsEnrollmentMap = snapshot.Observations.ToDictionary(o => o.ObservationId.Value, o => (o.EnrollmentId, o.StudySiteId, o.IsBlindedTreatment));

        var maskByAggregateId = new Dictionary<string, MaskReason?>(StringComparer.Ordinal)
        {
            [snapshot.StudyId.ToString()] = null,
        };
        var maskByTargetGuid = new Dictionary<Guid, MaskReason?>
        {
            [snapshot.StudyId.Value] = null,
        };
        foreach (var protocol in snapshot.ProtocolVersions)
        {
            maskByTargetGuid[protocol.ProtocolVersionId.Value] = null;
            maskByAggregateId[protocol.ProtocolVersionId.ToString()] = null;
        }

        foreach (var site in snapshot.StudySites)
        {
            var siteMask = export.Visibility.Masks.For(NodeRef.For(site.StudySiteId));
            maskByTargetGuid[site.StudySiteId.Value] = siteMask;
            maskByAggregateId[site.StudySiteId.ToString()] = siteMask;
        }

        foreach (var enrollment in snapshot.Enrollments)
        {
            var eMask = export.Visibility.Masks.For(NodeRef.For(enrollment.EnrollmentId))
                ?? export.Visibility.Masks.For(NodeRef.For(enrollment.StudySiteId));
            maskByTargetGuid[enrollment.EnrollmentId.Value] = eMask;
            maskByAggregateId[enrollment.EnrollmentId.ToString()] = eMask;
            maskByAggregateId[enrollment.ParticipantId.ToString()] = eMask;
        }

        var designs = snapshot.ProtocolVersions.Where(p => p.Design is not null).Select(p => p.Design!).ToList();
        var blindedObsIds = snapshot.Observations
            .Where(o => o.IsBlindedTreatment && !export.Visibility.UnblindedEnrollments.Contains(o.EnrollmentId))
            .Select(o => o.ObservationId)
            .ToHashSet();

        foreach (var coll in snapshot.Collections)
        {
            var cMask = export.Visibility.Masks.For(NodeRef.For(coll.EnrollmentId))
                ?? export.Visibility.Masks.For(NodeRef.For(coll.StudySiteId));
            if (cMask is null
                && !export.Visibility.UnblindedEnrollments.Contains(coll.EnrollmentId)
                && (BlindedTreatmentClassifier.Instance.IsBlindedCollectionSpec(coll.CollectionSpecId, coll.CollectionSpecName, designs: designs)
                    || coll.ItemIdsByObservation.Keys.Any(blindedObsIds.Contains)))
            {
                cMask = MaskReason.Blinded;
            }

            maskByTargetGuid[coll.CollectionInstanceId.Value] = cMask;
            maskByAggregateId[coll.CollectionInstanceId.ToString()] = cMask;
        }

        foreach (var obs in snapshot.Observations)
        {
            var oMask = export.Visibility.Masks.For(NodeRef.For(obs.EnrollmentId))
                ?? export.Visibility.Masks.For(NodeRef.For(obs.StudySiteId))
                ?? export.Visibility.Masks.For(NodeRef.For(obs.ObservationId));
            if (oMask is null && obs.IsBlindedTreatment && !export.Visibility.UnblindedEnrollments.Contains(obs.EnrollmentId))
            {
                oMask = MaskReason.Blinded;
            }

            maskByTargetGuid[obs.ObservationId.Value] = oMask;
            maskByAggregateId[obs.ObservationId.ToString()] = oMask;
            foreach (var assertion in obs.Assertions)
            {
                maskByTargetGuid[assertion.AssertionId.Value] = oMask;
                maskByAggregateId[assertion.AssertionId.ToString()] = oMask;
            }
        }

        foreach (var lk in snapshot.Locks)
        {
            var lMask = ResolveLockEntryMask(lk, export, enrollmentSiteMap, collectionEnrollmentMap, obsEnrollmentMap);
            maskByTargetGuid[lk.LockId.Value] = lMask;
            maskByAggregateId[lk.LockId.ToString()] = lMask;
            if (lk.ReleaseAssertionId is { } relId)
            {
                maskByTargetGuid[relId.Value] = lMask;
                maskByAggregateId[relId.ToString()] = lMask;
            }
        }

        foreach (var att in snapshot.Attestations)
        {
            maskByTargetGuid.TryGetValue(att.TargetId, out var aMask);
            maskByAggregateId[att.AttestationId.ToString()] = aMask;
        }

        MaskReason? fallbackHiddenReason = null;
        foreach (var site in snapshot.StudySites)
        {
            var sm = export.Visibility.Masks.For(NodeRef.For(site.StudySiteId));
            if (sm is not null && sm != MaskReason.Blinded)
            {
                fallbackHiddenReason ??= sm;
            }
        }

        foreach (var enrollment in snapshot.Enrollments)
        {
            var em = export.Visibility.Masks.For(NodeRef.For(enrollment.EnrollmentId));
            if (em is not null && em != MaskReason.Blinded)
            {
                fallbackHiddenReason ??= em;
            }
        }

        var hasUnrevealedBlindedObs = snapshot.Observations.Any(o =>
                export.VisibleEnrollmentIds.Contains(o.EnrollmentId)
                && o.IsBlindedTreatment
                && !export.Visibility.UnblindedEnrollments.Contains(o.EnrollmentId))
            || snapshot.Locks.Any(l =>
                l.BlindedScope
                && (l.EnrollmentId is null
                    || (export.VisibleEnrollmentIds.Contains(l.EnrollmentId.Value)
                        && !export.Visibility.UnblindedEnrollments.Contains(l.EnrollmentId.Value))));
        var blindedSequences = snapshot.BlindedAuditSequences;
        var aggregateIdsBySequence = snapshot.AuditAggregateIdsBySequence;
        var entries = new List<BundleAuditEntryView>(snapshot.AuditEntries.Count);

        foreach (var audit in snapshot.AuditEntries)
        {
            var isStudyLevel = string.Equals(audit.Subject, "Study", StringComparison.OrdinalIgnoreCase);
            MaskReason? entryMask = null;

            if (!isStudyLevel)
            {
                if (aggregateIdsBySequence is not null && aggregateIdsBySequence.TryGetValue(audit.Sequence, out var aggId))
                {
                    if (!maskByAggregateId.TryGetValue(aggId, out entryMask))
                    {
                        if (fallbackHiddenReason is { } unmappedHidden)
                        {
                            hiddenReasons.Add(unmappedHidden);
                        }

                        continue;
                    }

                    if (entryMask is null && hasUnrevealedBlindedObs && blindedSequences?.Contains(audit.Sequence) is true)
                    {
                        entryMask = MaskReason.Blinded;
                    }
                }
                else
                {
                    if (fallbackHiddenReason is { } hiddenFallback)
                    {
                        entryMask = hiddenFallback;
                    }
                    else if (hasUnrevealedBlindedObs && (blindedSequences is null || blindedSequences.Contains(audit.Sequence)))
                    {
                        entryMask = MaskReason.Blinded;
                    }
                }
            }

            if (entryMask is { } hiddenScopeReason && hiddenScopeReason != MaskReason.Blinded)
            {
                hiddenReasons.Add(hiddenScopeReason);
                continue;
            }

            if (entryMask == MaskReason.Blinded)
            {
                entries.Add(new BundleAuditEntryView(
                    Sequence: audit.Sequence,
                    EventKind: "masked",
                    ObservationRef: "masked",
                    Revision: null,
                    RecordedAt: audit.RecordedAt,
                    ActorId: null,
                    Summary: "masked",
                    Masked: true,
                    MaskReason: MaskReason.Blinded.ToString()));
                continue;
            }

            entries.Add(new BundleAuditEntryView(
                Sequence: audit.Sequence,
                EventKind: audit.Action,
                ObservationRef: audit.Subject,
                Revision: audit.Version is { } ver ? (int)ver : null,
                RecordedAt: audit.RecordedAt,
                ActorId: audit.ActorId,
                Summary: audit.ReasonForChange,
                Masked: false,
                MaskReason: null));
        }

        return (entries, hiddenReasons);
    }

}
