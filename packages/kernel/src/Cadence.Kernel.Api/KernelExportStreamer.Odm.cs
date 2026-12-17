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
    public static async Task WriteStudyOdmXmlAsync(
        Stream destination,
        ProjectedStudyExport export,
        CancellationToken cancellationToken)
    {
        var snapshot = export.Snapshot;
        var latestProtocol = snapshot.ProtocolVersions.Count > 0 ? snapshot.ProtocolVersions[^1] : null;
        var mdvOid = $"MDV.{(latestProtocol?.Number ?? 1).ToString(CultureInfo.InvariantCulture)}";

        var settings = new XmlWriterSettings
        {
            Async = true,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            CloseOutput = false,
        };

        await using var xml = XmlWriter.Create(destination, settings);
        await xml.WriteStartDocumentAsync().ConfigureAwait(false);
        await xml.WriteStartElementAsync(null, "ODM", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync("xmlns", "cadence", null, CadenceNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "ODMVersion", null, "1.3.2").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "FileType", null, "Snapshot").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "FileOID", null, $"ODM.{snapshot.StudyCode}.{snapshot.KnownAt.ToUniversalTime():yyyyMMddTHHmmssZ}").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "CreationDateTime", null, FormatInstant(export.GeneratedAt)).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "AsOfDateTime", null, FormatInstant(snapshot.KnownAt)).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "Originator", null, "Cadence Clinical Kernel").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "SourceSystem", null, "Cadence.Kernel.Api").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync("cadence", "ValidAt", CadenceNamespace, FormatInstant(snapshot.ValidAt)).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync("cadence", "KnownAt", CadenceNamespace, FormatInstant(snapshot.KnownAt)).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync("cadence", "LockFilter", CadenceNamespace, export.LockFilter).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync("cadence", "HiddenMoreExist", CadenceNamespace, export.Hidden.MoreExist ? "true" : "false").ConfigureAwait(false);
        if (export.Hidden.MoreExist)
        {
            await xml.WriteAttributeStringAsync("cadence", "HiddenReasons", CadenceNamespace, string.Join(',', export.Hidden.Reasons)).ConfigureAwait(false);
        }

        await WriteOdmStudyMetadataAsync(
            xml,
            snapshot.StudyCode,
            snapshot.StudyTitle,
            snapshot.ProtocolVersions,
            export.Rows).ConfigureAwait(false);

        var (visibleAttestations, blindedSignatureAttestationIds) = FilterStudyOdmAttestations(export);

        await WriteOdmAdminDataAsync(xml, snapshot.StudyCode, visibleAttestations, blindedSignatureAttestationIds).ConfigureAwait(false);

        if (export.HiddenScopes.MoreExist)
        {
            await xml.WriteStartElementAsync("cadence", "HiddenScopes", CadenceNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "MoreExist", null, "true").ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Reasons", null, string.Join(',', export.HiddenScopes.Reasons)).ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        await xml.WriteStartElementAsync(null, "ClinicalData", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "StudyOID", null, snapshot.StudyCode).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "MetaDataVersionOID", null, mdvOid).ConfigureAwait(false);

        var visibleRowsByEnrollment = export.Rows
            .GroupBy(r => r.EnrollmentRef, StringComparer.Ordinal)
            .ToList();

        var attestationsByTarget = visibleAttestations
            .GroupBy(a => (a.TargetId, a.TargetVersion))
            .OrderBy(g => g.Key.TargetId)
            .ThenBy(g => g.Key.TargetVersion ?? 0L)
            .GroupBy(g => g.Key.TargetId)
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(vg => vg).ToList());

        foreach (var enrollmentGroup in visibleRowsByEnrollment)
        {
            var first = enrollmentGroup.First();
            await xml.WriteStartElementAsync(null, "SubjectData", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "SubjectKey", null, first.SubjectCode).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync("cadence", "EnrollmentRef", CadenceNamespace, first.EnrollmentRef).ConfigureAwait(false);

            await xml.WriteStartElementAsync(null, "SiteRef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "LocationOID", null, first.SiteCode).ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);

            var byEvent = enrollmentGroup.GroupBy(r => r.PlannedActivityId ?? "SE.unscheduled", StringComparer.Ordinal);
            foreach (var eventGroup in byEvent)
            {
                await xml.WriteStartElementAsync(null, "StudyEventData", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "StudyEventOID", null, $"SE.{SanitizeOid(eventGroup.Key)}").ConfigureAwait(false);

                var byForm = eventGroup.GroupBy(
                    r => r.GroupingCollectionInstanceId is { } gcid
                        ? $"CI.{gcid.Value:D}"
                        : (r.CollectionInstanceRef ?? $"FORM.{r.CollectionSpecId}"),
                    StringComparer.Ordinal);
                foreach (var formGroup in byForm)
                {
                    var sample = formGroup.First();
                    var formOid = $"FORM.{SanitizeOid(sample.CollectionSpecId)}";
                    await xml.WriteStartElementAsync(null, "FormData", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "FormOID", null, formOid).ConfigureAwait(false);
                    var visibleRepeatKey = formGroup.FirstOrDefault(r => r.CollectionInstanceRef is not null)?.CollectionInstanceRef;
                    if (visibleRepeatKey is not null)
                    {
                        await xml.WriteAttributeStringAsync(null, "FormRepeatKey", null, visibleRepeatKey).ConfigureAwait(false);
                    }

                    await xml.WriteStartElementAsync(null, "ItemGroupData", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "ItemGroupOID", null, $"IG.{SanitizeOid(sample.CollectionSpecId)}").ConfigureAwait(false);

                    foreach (var row in formGroup)
                    {
                        await WriteOdmItemDataAsync(xml, row).ConfigureAwait(false);
                    }

                    await xml.WriteEndElementAsync().ConfigureAwait(false);

                    if (sample.GroupingCollectionInstanceId is { } formInstanceId
                        && attestationsByTarget.TryGetValue(formInstanceId.Value, out var formSigs))
                    {
                        foreach (var sig in formSigs)
                        {
                            await WriteOdmSignatureElementAsync(
                                xml,
                                sig,
                                first.SiteCode,
                                blindedSignatureAttestationIds.Contains(sig.AttestationId)).ConfigureAwait(false);
                        }
                    }

                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }

            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteEndDocumentAsync().ConfigureAwait(false);
        await xml.FlushAsync().ConfigureAwait(false);
    }

    public static KernelCasebookResponse BuildCasebookModel(
        EnrollmentCasebookSnapshot snapshot,
        DateTimeOffset generatedAt,
        string requestedBy,
        MaskReason? enrollmentMask,
        bool mayUnblind)
    {
        if (enrollmentMask is { } hiddenReason)
        {
            var maskedReasonText = hiddenReason.ToString();
            var maskedDigest = ComputeCanonicalCasebookDigest(
                snapshot.StudyCode,
                "masked",
                snapshot.ValidAt,
                snapshot.KnownAt,
                [],
                [],
                [],
                [],
                [],
                [],
                []);

            return new KernelCasebookResponse(
                Producer: ProducerName,
                GeneratedAt: generatedAt,
                RequestedBy: requestedBy,
                ValidAt: snapshot.ValidAt,
                KnownAt: snapshot.KnownAt,
                CasebookDigestSha256: maskedDigest,
                StudyRef: NodeRef.For(snapshot.StudyId).ToString(),
                StudyCode: snapshot.StudyCode,
                StudyTitle: snapshot.StudyTitle,
                SiteRef: "masked",
                SiteCode: "masked",
                EnrollmentRef: "masked",
                SubjectCode: "masked",
                EnrollmentStatus: null,
                Masked: true,
                Mask: maskedReasonText,
                Forms: [],
                Observations: [],
                Queries: [],
                Verifications: [],
                Locks: [],
                Attestations: [],
                AuditTrail: [],
                ProtocolVersions: snapshot.ProtocolVersions);
        }

        var designs = snapshot.ProtocolVersions
            .Where(p => p.Design is not null)
            .Select(p => p.Design!)
            .ToList();

        var blindedObservationIds = new HashSet<ObservationId>();
        var blindedCollectionIds = new HashSet<CollectionInstanceId>();
        var observations = new List<KernelCasebookObservationView>(snapshot.Observations.Count);

        foreach (var obs in snapshot.Observations)
        {
            if (obs.IsBlindedTreatment && !mayUnblind)
            {
                blindedObservationIds.Add(obs.ObservationId);
                if (obs.CollectionInstanceId is { } blindedCid)
                {
                    blindedCollectionIds.Add(blindedCid);
                }

                var maskedRevisions = obs.Revisions
                    .Select(r => new KernelCasebookRevisionView(
                        r.Number,
                        "masked",
                        "masked",
                        null,
                        null,
                        ReasonForChange: "masked",
                        RecordedBy: null,
                        ClinicalInstant.FromStored(r.RecordedAt, r.RecordedAtOffsetMinutes, r.RecordedAtTimeZone).ToSourceDateTimeOffset(),
                        r.RecordedUntil,
                        Superseded: r.RecordedUntil is not null,
                        RecordedAtTimeZone: r.RecordedAtTimeZone,
                        RecordedAtOffsetMinutes: r.RecordedAtOffsetMinutes))
                    .ToList();

                observations.Add(new KernelCasebookObservationView(
                    Ref: "masked",
                    CollectionInstanceRef: null,
                    obs.CollectionSpecId,
                    obs.ItemId,
                    obs.Concept.ToString(),
                    obs.ConceptCode,
                    obs.ConceptLabel,
                    ClinicalInstant.FromStored(obs.ObservedAt, obs.ObservedAtOffsetMinutes, obs.ObservedAtTimeZone).ToSourceDateTimeOffset(),
                    obs.CurrentRevision.Number,
                    ValueKind: "masked",
                    DisplayValue: "masked",
                    NumericValue: null,
                    Unit: null,
                    EffectiveLock: obs.EffectiveLock?.ToString(),
                    Masked: true,
                    Mask: MaskReason.Blinded.ToString(),
                    Revisions: maskedRevisions,
                    GroupingFormId: obs.CollectionInstanceId?.Value,
                    ObservedAtTimeZone: obs.ObservedAtTimeZone,
                    ObservedAtOffsetMinutes: obs.ObservedAtOffsetMinutes));
                continue;
            }

            var revisions = obs.Revisions
                .Select(r =>
                {
                    var revNumeric = r.Value is QuantityValue qv ? qv.Value : (decimal?)null;
                    var revUnit = r.Value is QuantityValue qu ? qu.Unit : null;
                    var revDisplay = r.Value is QuantityValue qr ? qr.ToResultString() : r.Value.ToDisplayString();
                    return new KernelCasebookRevisionView(
                        r.Number,
                        r.Value.Kind.ToString(),
                        revDisplay,
                        revNumeric,
                        revUnit,
                        r.ReasonForChange,
                        r.RecordedBy,
                        ClinicalInstant.FromStored(r.RecordedAt, r.RecordedAtOffsetMinutes, r.RecordedAtTimeZone).ToSourceDateTimeOffset(),
                        r.RecordedUntil,
                        Superseded: r.RecordedUntil is not null,
                        RecordedAtTimeZone: r.RecordedAtTimeZone,
                        RecordedAtOffsetMinutes: r.RecordedAtOffsetMinutes);
                })
                .ToList();

            var cur = obs.CurrentRevision.Value;
            observations.Add(new KernelCasebookObservationView(
                NodeRef.For(obs.ObservationId, obs.CurrentRevision.Number).ToString(),
                obs.CollectionInstanceId is { } cid2 ? NodeRef.For(cid2).ToString() : null,
                obs.CollectionSpecId,
                obs.ItemId,
                obs.Concept.ToString(),
                obs.ConceptCode,
                obs.ConceptLabel,
                ClinicalInstant.FromStored(obs.ObservedAt, obs.ObservedAtOffsetMinutes, obs.ObservedAtTimeZone).ToSourceDateTimeOffset(),
                obs.CurrentRevision.Number,
                cur.Kind.ToString(),
                cur is QuantityValue cq ? cq.ToResultString() : cur.ToDisplayString(),
                cur is QuantityValue cqv ? cqv.Value : null,
                cur is QuantityValue cqu ? cqu.Unit : null,
                obs.EffectiveLock?.ToString(),
                Masked: false,
                Mask: null,
                Revisions: revisions,
                GroupingFormId: obs.CollectionInstanceId?.Value,
                ObservedAtTimeZone: obs.ObservedAtTimeZone,
                ObservedAtOffsetMinutes: obs.ObservedAtOffsetMinutes));
        }

        var formsWithBlindedObservations = new HashSet<Guid>();
        var completelyBlindedFormGuids = new HashSet<Guid>();
        var forms = snapshot.Collections
            .Select(c =>
            {
                var hasBlindedObs = !mayUnblind && c.ItemIdsByObservation.Keys.Any(blindedObservationIds.Contains);
                var isBlindedForm = !mayUnblind
                    && (BlindedTreatmentClassifier.Instance.IsBlindedCollectionSpec(c.CollectionSpecId, c.CollectionSpecName, designs: designs)
                        || (c.ItemIdsByObservation.Count > 0 && c.ItemIdsByObservation.Keys.All(blindedObservationIds.Contains)));
                if (hasBlindedObs || isBlindedForm)
                {
                    formsWithBlindedObservations.Add(c.CollectionInstanceId.Value);
                }

                if (isBlindedForm)
                {
                    completelyBlindedFormGuids.Add(c.CollectionInstanceId.Value);
                }

                return new KernelCasebookFormView(
                    isBlindedForm ? "masked" : NodeRef.For(c.CollectionInstanceId).ToString(),
                    c.CollectionSpecId,
                    c.CollectionSpecName,
                    c.PlannedActivityId,
                    c.PlannedActivityName,
                    ClinicalInstant.FromStored(c.CollectedAt, c.CollectedAtOffsetMinutes, c.CollectedAtTimeZone).ToSourceDateTimeOffset(),
                    ClinicalInstant.FromStored(c.OpenedAt, c.OpenedAtOffsetMinutes, c.OpenedAtTimeZone).ToSourceDateTimeOffset(),
                    isBlindedForm ? null : c.OpenedBy,
                    hasBlindedObs || isBlindedForm ? null : c.ContentHashAtCut,
                    Masked: isBlindedForm,
                    Mask: isBlindedForm ? MaskReason.Blinded.ToString() : null,
                    GroupingFormId: c.CollectionInstanceId.Value,
                    CollectedAtTimeZone: c.CollectedAtTimeZone,
                    OpenedAtTimeZone: c.OpenedAtTimeZone);
            })
            .ToList();

        var blindedGuids = blindedObservationIds.Select(id => id.Value).ToHashSet();
        var blindedQueryGuids = snapshot.Assertions
            .Where(a => a.Kind == AssertionKind.Queried
                && ((a.Target.Kind == NodeKinds.Observation && blindedGuids.Contains(a.Target.Id))
                    || (a.Target.Kind == NodeKinds.CollectionInstance && formsWithBlindedObservations.Contains(a.Target.Id))))
            .Select(a => a.AssertionId.Value)
            .ToHashSet();

        var queries = snapshot.Assertions
            .Where(a => a.Kind is AssertionKind.Queried or AssertionKind.QueryAnswered)
            .Select(a =>
            {
                bool targetBlinded = (a.Target.Kind == NodeKinds.Observation && blindedGuids.Contains(a.Target.Id))
                    || (a.Target.Kind == NodeKinds.CollectionInstance && formsWithBlindedObservations.Contains(a.Target.Id))
                    || (a.Target.Kind == NodeKinds.Assertion && blindedQueryGuids.Contains(a.Target.Id));
                return new KernelCasebookQueryView(
                    targetBlinded ? "masked" : NodeRef.For(a.AssertionId).ToString(),
                    a.Kind.ToString(),
                    targetBlinded ? "masked" : a.Target.ToString(),
                    targetBlinded ? "masked" : a.Text,
                    targetBlinded ? null : a.AssertedBy,
                    a.AssertedAt,
                    targetBlinded ? "masked" : a.ReasonForChange,
                    Closed: a.RetractedBy is not null,
                    ClosedAt: a.RetractedAt,
                    Revision: targetBlinded ? null : a.Revision);
            })
            .ToList();

        var verifications = snapshot.Assertions
            .Where(a => a.Kind == AssertionKind.Verified)
            .Select(a =>
            {
                bool targetBlinded = a.Target.Kind == NodeKinds.Observation && blindedGuids.Contains(a.Target.Id);
                return new KernelCasebookVerificationView(
                    targetBlinded ? "masked" : NodeRef.For(a.AssertionId).ToString(),
                    targetBlinded ? "masked" : a.Target.ToString(),
                    targetBlinded ? null : a.Revision,
                    targetBlinded ? null : a.AssertedBy,
                    a.AssertedAt,
                    targetBlinded ? "masked" : a.ReasonForChange,
                    Retracted: a.RetractedBy is not null,
                    RetractedAt: a.RetractedAt);
            })
            .ToList();

        bool IsCasebookLockBlinded(StudyLockEntry l) =>
            !mayUnblind
            && (l.BlindedScope
                || (l.Scope.Kind == NodeKinds.Observation && blindedGuids.Contains(l.Scope.Id))
                || (l.Scope.Kind == NodeKinds.CollectionInstance && formsWithBlindedObservations.Contains(l.Scope.Id)));

        var blindedLockTargetGuids = new HashSet<Guid>();
        var blindedLockAttestationIds = new HashSet<AttestationId>();
        foreach (var l in snapshot.Locks.Where(IsCasebookLockBlinded))
        {
            blindedLockTargetGuids.Add(l.LockId.Value);
            blindedLockAttestationIds.Add(l.AttestationId);
            if (l.ReleaseAssertionId is { } relId)
            {
                blindedLockTargetGuids.Add(relId.Value);
            }

            if (l.ReleaseAttestationId is { } relAttId)
            {
                blindedLockAttestationIds.Add(relAttId);
            }
        }

        var locks = snapshot.Locks
            .Select(l => IsCasebookLockBlinded(l)
                ? KernelLockResponse.FromMasked(l, MaskReason.Blinded)
                : KernelLockResponse.FromVisible(l))
            .ToList();

        var blindedLockGuids = snapshot.Locks
            .Where(IsCasebookLockBlinded)
            .SelectMany(l => l.ReleaseAssertionId is { } rel ? new[] { l.LockId.Value, rel.Value } : [l.LockId.Value])
            .ToHashSet();

        var attestations = snapshot.Attestations
            .Select(a =>
            {
                bool isBlindedObsOrLock = (a.TargetKind == NodeKinds.Observation && blindedGuids.Contains(a.TargetId))
                    || blindedLockTargetGuids.Contains(a.TargetId)
                    || blindedLockAttestationIds.Contains(a.AttestationId)
                    || completelyBlindedFormGuids.Contains(a.TargetId);
                bool isBlindedForm = formsWithBlindedObservations.Contains(a.TargetId);
                if (isBlindedObsOrLock)
                {
                    return new KernelCasebookAttestationView(
                        "masked",
                        "masked",
                        a.Meaning.ToString(),
                        "masked",
                        a.AuthenticatedAt,
                        a.Method,
                        a.RecordedAt,
                        "masked",
                        "masked");
                }

                return new KernelCasebookAttestationView(
                    NodeRef.For(a.AttestationId).ToString(),
                    new NodeRef(a.TargetKind, a.TargetId, a.TargetVersion).ToString(),
                    a.Meaning.ToString(),
                    isBlindedForm ? "masked" : a.ActorId,
                    a.AuthenticatedAt,
                    a.Method,
                    a.RecordedAt,
                    isBlindedForm ? "masked" : a.TargetContentHash,
                    isBlindedForm ? "masked" : a.Reason);
            })
            .ToList();

        var auditTrail = ProjectAuditTrail(snapshot, mayUnblind, blindedObservationIds.Count > 0 || formsWithBlindedObservations.Count > 0 || blindedLockGuids.Count > 0);

        var canonicalDigest = ComputeCanonicalCasebookDigest(
            snapshot.StudyCode,
            snapshot.SubjectCode,
            snapshot.ValidAt,
            snapshot.KnownAt,
            forms,
            observations,
            queries,
            verifications,
            locks,
            attestations,
            auditTrail);

        return new KernelCasebookResponse(
            Producer: ProducerName,
            GeneratedAt: generatedAt,
            RequestedBy: requestedBy,
            ValidAt: snapshot.ValidAt,
            KnownAt: snapshot.KnownAt,
            CasebookDigestSha256: canonicalDigest,
            StudyRef: NodeRef.For(snapshot.StudyId).ToString(),
            StudyCode: snapshot.StudyCode,
            StudyTitle: snapshot.StudyTitle,
            SiteRef: NodeRef.For(snapshot.StudySiteId).ToString(),
            SiteCode: snapshot.SiteCode,
            EnrollmentRef: NodeRef.For(snapshot.EnrollmentId).ToString(),
            SubjectCode: snapshot.SubjectCode,
            EnrollmentStatus: snapshot.StatusAtCut?.ToString(),
            Masked: false,
            Mask: null,
            Forms: forms,
            Observations: observations,
            Queries: queries,
            Verifications: verifications,
            Locks: locks,
            Attestations: attestations,
            AuditTrail: auditTrail,
            ProtocolVersions: snapshot.ProtocolVersions,
            SiteTimeZone: snapshot.SiteTimeZone);
    }

}
