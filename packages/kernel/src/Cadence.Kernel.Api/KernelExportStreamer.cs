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

/// <summary>
/// Streamed format writers for CSV, CDISC ODM v1.3.2 XML, CDISC Dataset-JSON v1.1.0, and participant casebooks.
/// Preserves <see cref="decimal"/> precision with <see cref="CultureInfo.InvariantCulture"/> and uses caller-provided
/// <c>IClock</c> timestamps exclusively.
/// </summary>
internal static partial class KernelExportStreamer
{
    public const string ProducerName = "Cadence.Kernel.Api/CasebookExporter/1.0";
    private const string OdmNamespace = "http://www.cdisc.org/ns/odm/v1.3";
    private const string CadenceNamespace = "https://cadence.clinical/ns/kernel-export/v1";

    private static readonly JsonSerializerOptions CasebookJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    public static async Task WriteStudyCsvAsync(
        Stream destination,
        ProjectedStudyExport export,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 16384, leaveOpen: true);

        const string header = "study_code,site_code,subject_code,enrollment_ref,observation_ref,collection_instance_ref,collection_spec_id,planned_activity_id,item_id,concept_ref,concept_code,concept_label,observed_at,revision,value_kind,result_text,result_decimal,result_unit,lock_state,masked,mask_reason,recorded_by,recorded_at,valid_at,known_at";
        await writer.WriteLineAsync(header.AsMemory(), cancellationToken).ConfigureAwait(false);

        var validAtIso = FormatInstant(export.Snapshot.ValidAt);
        var knownAtIso = FormatInstant(export.Snapshot.KnownAt);

        foreach (var row in export.Rows)
        {
            var fields = new[]
            {
                row.StudyCode,
                row.SiteCode,
                row.SubjectCode,
                row.EnrollmentRef,
                row.ObservationRef,
                row.CollectionInstanceRef ?? string.Empty,
                row.CollectionSpecId,
                row.PlannedActivityId ?? string.Empty,
                row.ItemId,
                row.ConceptRef,
                row.ConceptCode,
                row.ConceptLabel,
                row.ObservedAt is { } obsAt ? FormatInstantWithOffset(obsAt, row.ObservedAtOffsetMinutes) : string.Empty,
                row.Revision?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                row.ValueKind,
                row.ResultText,
                row.ResultDecimal?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                row.ResultUnit ?? string.Empty,
                row.LockState ?? string.Empty,
                row.Masked ? "true" : "false",
                row.MaskReason ?? string.Empty,
                row.RecordedBy ?? string.Empty,
                row.RecordedAt is { } recAt ? FormatInstantWithOffset(recAt, row.RecordedAtOffsetMinutes) : string.Empty,
                validAtIso,
                knownAtIso,
            };

            var line = string.Join(',', fields.Select(EscapeCsvField));
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }


    public static Task WriteCasebookJsonAsync(
        Stream destination,
        KernelCasebookResponse casebook,
        CancellationToken cancellationToken) =>
        JsonSerializer.SerializeAsync(destination, casebook, CasebookJsonOptions, cancellationToken);


    public static async Task WriteCasebookHtmlAsync(
        Stream destination,
        KernelCasebookResponse casebook,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 16384, leaveOpen: true);
        var sb = new StringBuilder(4096);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\" />");
        sb.AppendLine($"  <title>Participant Casebook - {Html(casebook.SubjectCode)}</title>");
        sb.AppendLine("  <style>body{font-family:system-ui,sans-serif;margin:2rem;color:#111}table{width:100%;border-collapse:collapse;margin-bottom:1.5rem}th,td{border:1px solid #cbd5e1;padding:0.5rem;text-align:left;font-size:0.875rem}th{background:#f8fafc}.badge{display:inline-block;padding:0.15rem 0.45rem;border-radius:4px;background:#e2e8f0;font-size:0.75rem}</style>");
        sb.AppendLine("</head>");
        sb.AppendLine($"<body data-casebook-sha256=\"{Html(casebook.CasebookDigestSha256)}\">");
        sb.AppendLine($"  <h1>Participant Casebook: {Html(casebook.SubjectCode)}</h1>");
        var siteLabel = string.IsNullOrWhiteSpace(casebook.SiteTimeZone)
            ? casebook.SiteCode
            : $"{casebook.SiteCode} ({casebook.SiteTimeZone})";
        sb.AppendLine($"  <p><strong>Study:</strong> {Html(casebook.StudyCode)} ({Html(casebook.StudyTitle)}) | <strong>Site:</strong> {Html(siteLabel)} | <strong>As Of:</strong> {Html(FormatInstant(casebook.KnownAt))} | <strong>Generated:</strong> {Html(FormatInstant(casebook.GeneratedAt))}</p>");
        sb.AppendLine($"  <p><strong>Producer:</strong> {Html(casebook.Producer)} | <strong>Canonical SHA-256:</strong> <code>{Html(casebook.CasebookDigestSha256)}</code></p>");

        if (casebook.Masked)
        {
            sb.AppendLine($"  <p class=\"badge\">masked ({Html(casebook.Mask ?? "NotPermitted")})</p>");
        }

        sb.AppendLine("  <h2>Clinical Observations &amp; Revisions</h2>");
        sb.AppendLine("  <table><thead><tr><th>Item</th><th>Concept</th><th>Current Value</th><th>Revision</th><th>Lock</th><th>Mask</th><th>History</th></tr></thead><tbody>");
        foreach (var obs in casebook.Observations)
        {
            var observedZone = string.IsNullOrWhiteSpace(obs.ObservedAtTimeZone)
                ? string.Empty
                : $" {obs.ObservedAtTimeZone}";
            var observedSuffix = obs.ObservedAt is { } obsAt
                ? $" [observed: {FormatInstantWithOffset(obsAt, obs.ObservedAtOffsetMinutes)}{observedZone}]"
                : string.Empty;
            var history = string.Join("; ", obs.Revisions.Select(r =>
                $"r{r.Revision.ToString(CultureInfo.InvariantCulture)}: {r.DisplayValue}{(r.Unit is not null ? $" {r.Unit}" : string.Empty)} at {FormatInstantWithOffset(r.RecordedAt, r.RecordedAtOffsetMinutes)} ({r.ReasonForChange ?? "n/a"}){(r.Superseded ? " [superseded]" : string.Empty)}"));
            var valWithUnit = obs.Unit is not null && !obs.Masked ? $"{obs.DisplayValue} {obs.Unit}" : obs.DisplayValue;
            sb.AppendLine($"    <tr><td>{Html(obs.ItemId ?? "-")}</td><td>{Html(obs.ConceptLabel)}</td><td>{Html(valWithUnit)}</td><td>{Html(obs.CurrentRevision?.ToString(CultureInfo.InvariantCulture) ?? "-")}</td><td>{Html(obs.EffectiveLock ?? "Unlocked")}</td><td>{Html(obs.Mask ?? "-")}</td><td>{Html($"{history}{observedSuffix}")}</td></tr>");
        }

        sb.AppendLine("  </tbody></table>");

        sb.AppendLine("  <h2>Queries &amp; Source Data Verifications</h2>");
        sb.AppendLine("  <table><thead><tr><th>Kind</th><th>Target</th><th>Detail</th><th>Actor</th><th>Recorded At</th><th>State</th></tr></thead><tbody>");
        foreach (var q in casebook.Queries)
        {
            var targetLabel = q.Revision is { } qRev
                ? $"{q.TargetRef} (r{qRev.ToString(CultureInfo.InvariantCulture)})"
                : q.TargetRef;
            var detail = !string.IsNullOrWhiteSpace(q.ReasonForChange) && q.ReasonForChange != "masked"
                ? $"{q.Text ?? string.Empty} ({q.ReasonForChange})"
                : q.Text ?? string.Empty;
            sb.AppendLine($"    <tr><td>{Html(q.Kind)}</td><td>{Html(targetLabel)}</td><td>{Html(detail)}</td><td>{Html(q.AssertedBy ?? "-")}</td><td>{Html(FormatInstant(q.AssertedAt))}</td><td>{(q.Closed ? "Closed" : "Open")}</td></tr>");
        }

        foreach (var v in casebook.Verifications)
        {
            sb.AppendLine($"    <tr><td>Verified</td><td>{Html(v.ObservationRef)} (r{Html(v.Revision?.ToString(CultureInfo.InvariantCulture) ?? "1")})</td><td>{Html(v.ReasonForChange ?? string.Empty)}</td><td>{Html(v.VerifiedBy ?? "-")}</td><td>{Html(FormatInstant(v.VerifiedAt))}</td><td>{(v.Retracted ? "Retracted" : "Active")}</td></tr>");
        }

        sb.AppendLine("  </tbody></table>");

        sb.AppendLine("  <h2>Electronic Signatures (21 CFR Part 11 Attestations)</h2>");
        sb.AppendLine("  <table><thead><tr><th>Attestation</th><th>Target</th><th>Meaning</th><th>Signer</th><th>Method</th><th>Signed At</th><th>Content Hash</th></tr></thead><tbody>");
        foreach (var a in casebook.Attestations)
        {
            sb.AppendLine($"    <tr><td>{Html(a.Ref)}</td><td>{Html(a.TargetRef)}</td><td>{Html(a.Meaning)}</td><td>{Html(a.SignerId)}</td><td>{Html(a.Method)}</td><td>{Html(FormatInstant(a.SignedAt))}</td><td><code>{Html(a.TargetContentHash)}</code></td></tr>");
        }

        sb.AppendLine("  </tbody></table>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        await writer.WriteAsync(sb.ToString().AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task WriteCasebookPdfAsync(
        Stream destination,
        KernelCasebookResponse casebook,
        CancellationToken cancellationToken)
    {
        var lines = BuildCasebookPdfLines(casebook);
        var pages = PaginatePdfLines(lines, maxLinesPerPage: 44);
        var pdfBytes = RenderPdf17Document(casebook, pages);
        await destination.WriteAsync(pdfBytes, cancellationToken).ConfigureAwait(false);
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
    }


    private static IReadOnlyList<ObservationAuditView> ProjectAuditTrail(
        EnrollmentCasebookSnapshot snapshot,
        bool mayUnblind,
        bool hasBlindedData)
    {
        if (mayUnblind || snapshot.AuditEntries.Count == 0 || !hasBlindedData)
        {
            return snapshot.AuditEntries;
        }

        if (snapshot.BlindedAuditSequences is { } blindedSequences)
        {
            if (blindedSequences.Count == 0)
            {
                return snapshot.AuditEntries;
            }

            return snapshot.AuditEntries
                .Select(entry => blindedSequences.Contains(entry.Sequence)
                    ? new ObservationAuditView(entry.Sequence, entry.RecordedAt, "masked", "masked", "masked", null, "masked")
                    : entry)
                .ToList();
        }

        return snapshot.AuditEntries
            .Select(entry => string.Equals(entry.Subject, "Enrollment", StringComparison.OrdinalIgnoreCase)
                ? entry
                : new ObservationAuditView(entry.Sequence, entry.RecordedAt, "masked", "masked", "masked", null, "masked"))
            .ToList();
    }

    private static string ComputeCanonicalCasebookDigest(
        string studyCode,
        string subjectCode,
        DateTimeOffset validAt,
        DateTimeOffset knownAt,
        IReadOnlyList<KernelCasebookFormView> forms,
        IReadOnlyList<KernelCasebookObservationView> observations,
        IReadOnlyList<KernelCasebookQueryView> queries,
        IReadOnlyList<KernelCasebookVerificationView> verifications,
        IReadOnlyList<KernelLockResponse> locks,
        IReadOnlyList<KernelCasebookAttestationView> attestations,
        IReadOnlyList<ObservationAuditView> auditTrail)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            study_code = studyCode,
            subject_code = subjectCode,
            valid_at = FormatInstant(validAt),
            known_at = FormatInstant(knownAt),
            forms,
            observations,
            queries,
            verifications,
            locks,
            attestations,
            audit_trail = auditTrail,
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

}
