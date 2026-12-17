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
    private static async Task WriteOdmAdminDataAsync(
        XmlWriter xml,
        string studyCode,
        IReadOnlyList<ExportAttestationSnapshot> attestations,
        IReadOnlySet<AttestationId> blindedSignatureAttestationIds)
    {
        if (attestations.Count == 0)
        {
            return;
        }

        await xml.WriteStartElementAsync(null, "AdminData", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "StudyOID", null, studyCode).ConfigureAwait(false);
        foreach (var att in attestations)
        {
            await xml.WriteStartElementAsync(null, "SignatureDef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "OID", null, $"SD.{att.AttestationId}").ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Methodology", null, "Electronic").ConfigureAwait(false);
            await xml.WriteElementStringAsync(null, "Meaning", OdmNamespace, att.Meaning.ToString()).ConfigureAwait(false);
            if (!blindedSignatureAttestationIds.Contains(att.AttestationId))
            {
                await xml.WriteElementStringAsync(null, "LegalReason", OdmNamespace, att.Reason).ConfigureAwait(false);
            }

            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WriteOdmItemDataAsync(XmlWriter xml, ProjectedObservationRow row)
    {
        var itemOid = $"IT.{SanitizeOid(row.ItemId)}";
        await xml.WriteStartElementAsync(null, "ItemData", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "ItemOID", null, itemOid).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "Value", null, row.ResultText).ConfigureAwait(false);
        if (row.ResultUnit is not null)
        {
            await xml.WriteAttributeStringAsync("cadence", "Unit", CadenceNamespace, row.ResultUnit).ConfigureAwait(false);
        }

        if (row.LockState is not null)
        {
            await xml.WriteAttributeStringAsync("cadence", "LockState", CadenceNamespace, row.LockState).ConfigureAwait(false);
        }

        if (!row.Masked && row.ObservedAt is { } rowObsAt)
        {
            await xml.WriteAttributeStringAsync("cadence", "ObservedAt", CadenceNamespace, FormatInstantWithOffset(rowObsAt, row.ObservedAtOffsetMinutes)).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(row.ObservedAtTimeZone))
            {
                await xml.WriteAttributeStringAsync("cadence", "ObservedAtTimeZone", CadenceNamespace, row.ObservedAtTimeZone).ConfigureAwait(false);
            }
        }

        if (row.Masked)
        {
            await xml.WriteAttributeStringAsync("cadence", "Masked", CadenceNamespace, "true").ConfigureAwait(false);
            await xml.WriteAttributeStringAsync("cadence", "MaskReason", CadenceNamespace, row.MaskReason ?? "Blinded").ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
            return;
        }

        if (row.SourceObservation is { } source)
        {
            var latestRev = source.CurrentRevision;
            await xml.WriteStartElementAsync(null, "AuditRecord", OdmNamespace).ConfigureAwait(false);
            await xml.WriteStartElementAsync(null, "UserRef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "UserOID", null, latestRev.RecordedBy).ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
            await xml.WriteStartElementAsync(null, "LocationRef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "LocationOID", null, row.SiteCode).ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
            await xml.WriteElementStringAsync(null, "DateTimeStamp", OdmNamespace, FormatInstantWithOffset(latestRev.RecordedAt, latestRev.RecordedAtOffsetMinutes)).ConfigureAwait(false);
            await xml.WriteElementStringAsync(null, "ReasonForChange", OdmNamespace, latestRev.ReasonForChange).ConfigureAwait(false);
            await xml.WriteElementStringAsync(null, "SourceID", OdmNamespace, row.ObservationRef).ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);

            if (source.Revisions.Count > 1)
            {
                await xml.WriteStartElementAsync("cadence", "Revisions", CadenceNamespace).ConfigureAwait(false);
                foreach (var rev in source.Revisions)
                {
                    await xml.WriteStartElementAsync("cadence", "Revision", CadenceNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Number", null, rev.Number.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    var revDisplay = rev.Value is QuantityValue qv ? qv.ToResultString() : rev.Value.ToDisplayString();
                    await xml.WriteAttributeStringAsync(null, "Value", null, revDisplay).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "RecordedBy", null, rev.RecordedBy).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "RecordedAt", null, FormatInstantWithOffset(rev.RecordedAt, rev.RecordedAtOffsetMinutes)).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "ReasonForChange", null, rev.ReasonForChange).ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WriteOdmSignatureElementAsync(
        XmlWriter xml,
        ExportAttestationSnapshot att,
        string siteCode,
        bool blindedSignature)
    {
        await xml.WriteStartElementAsync(null, "Signature", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(
            "cadence",
            "TargetRef",
            CadenceNamespace,
            blindedSignature ? "masked" : new NodeRef(att.TargetKind, att.TargetId, att.TargetVersion).ToString()).ConfigureAwait(false);
        if (!blindedSignature && att.TargetVersion is { } targetVersion)
        {
            await xml.WriteAttributeStringAsync(
                "cadence",
                "TargetVersion",
                CadenceNamespace,
                targetVersion.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        }

        await xml.WriteStartElementAsync(null, "UserRef", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "UserOID", null, blindedSignature ? "masked" : att.ActorId).ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteStartElementAsync(null, "LocationRef", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "LocationOID", null, siteCode).ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteStartElementAsync(null, "SignatureRef", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "SignatureOID", null, $"SD.{att.AttestationId}").ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "DateTimeStamp", OdmNamespace, FormatInstant(att.RecordedAt)).ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

}
