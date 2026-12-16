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
    private static List<PdfStyledLine> BuildCasebookPdfLines(KernelCasebookResponse casebook)
    {
        var siteLabel = string.IsNullOrWhiteSpace(casebook.SiteTimeZone)
            ? casebook.SiteCode
            : $"{casebook.SiteCode} ({casebook.SiteTimeZone})";
        var lines = new List<PdfStyledLine>(128)
        {
            new(PdfFontKind.Heading, 15, $"Participant Casebook: {casebook.SubjectCode}"),
            new(PdfFontKind.Body, 10, $"Study: {casebook.StudyCode} ({casebook.StudyTitle}) | Site: {siteLabel} | Status: {casebook.EnrollmentStatus ?? "n/a"}"),
            new(PdfFontKind.Body, 9, $"Enrollment Ref: {casebook.EnrollmentRef} | Site Ref: {casebook.SiteRef} | Requested By: {casebook.RequestedBy}"),
            new(PdfFontKind.Body, 9, $"Valid At: {FormatInstant(casebook.ValidAt)} | Known At: {FormatInstant(casebook.KnownAt)} | Generated At: {FormatInstant(casebook.GeneratedAt)}"),
            new(PdfFontKind.Mono, 8, $"Producer: {casebook.Producer} | Canonical SHA-256: {casebook.CasebookDigestSha256}"),
        };

        if (casebook.Masked)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 10, $"K-AUTH-4 Visibility Notice: masked ({casebook.Mask ?? "NotPermitted"})"));
        }

        lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, string.Empty));
        lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 11, "1. Forms & Collection Instances"));
        if (casebook.Forms.Count == 0)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, "No collection instances recorded at this bitemporal coordinate."));
        }
        else
        {
            foreach (var form in casebook.Forms)
            {
                var formDetail = form.Masked
                    ? $"[masked ({form.Mask ?? "NotPermitted"})]"
                    : $"{form.Title} ({form.CollectionSpecId}) | Visit: {form.PlannedActivityName ?? form.PlannedActivityId ?? "Unscheduled"} | Ref: {form.Ref}";
                AppendWrappedLines(lines, PdfFontKind.Body, 9, $"- {formDetail}", maxChars: 96);
            }
        }

        lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, string.Empty));
        lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 11, "2. Clinical Observations & Revision History"));
        if (casebook.Observations.Count == 0)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, "No clinical observations recorded at this bitemporal coordinate."));
        }
        else
        {
            foreach (var obs in casebook.Observations)
            {
                var valWithUnit = obs.Unit is not null && !obs.Masked ? $"{obs.DisplayValue} {obs.Unit}" : obs.DisplayValue;
                var maskSuffix = obs.Masked ? $" | Mask: masked ({obs.Mask ?? "Blinded"})" : string.Empty;
                var observedSuffix = obs.ObservedAt is { } obsAt
                    ? $" | Observed: {FormatInstantWithOffset(obsAt, obs.ObservedAtOffsetMinutes)}"
                    : string.Empty;
                var obsLine = $"- [{obs.ItemId ?? obs.ConceptCode}] {obs.ConceptLabel}: {valWithUnit} (r{obs.CurrentRevision?.ToString(CultureInfo.InvariantCulture) ?? "-"}, Lock: {obs.EffectiveLock ?? "Unlocked"}{maskSuffix}{observedSuffix})";
                AppendWrappedLines(lines, PdfFontKind.Body, 9, obsLine, maxChars: 96);

                foreach (var rev in obs.Revisions)
                {
                    var revVal = rev.Unit is not null && !obs.Masked ? $"{rev.DisplayValue} {rev.Unit}" : rev.DisplayValue;
                    var stateTag = rev.Superseded ? "superseded" : "current";
                    var revLine = $"    r{rev.Revision.ToString(CultureInfo.InvariantCulture)} [{stateTag}] {revVal} | by {rev.RecordedBy ?? "masked"} at {FormatInstantWithOffset(rev.RecordedAt, rev.RecordedAtOffsetMinutes)} | reason: {rev.ReasonForChange ?? "n/a"}";
                    AppendWrappedLines(lines, PdfFontKind.Mono, 8, revLine, maxChars: 102);
                }
            }
        }

        lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, string.Empty));
        lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 11, "3. Queries & Source Data Verifications"));
        if (casebook.Queries.Count == 0 && casebook.Verifications.Count == 0)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, "No queries or source data verifications recorded."));
        }
        else
        {
            foreach (var q in casebook.Queries)
            {
                var qTarget = q.Revision is { } qRev
                    ? $"{q.TargetRef} (r{qRev.ToString(CultureInfo.InvariantCulture)})"
                    : q.TargetRef;
                var qDetail = !string.IsNullOrWhiteSpace(q.ReasonForChange) && q.ReasonForChange != "masked"
                    ? $"{q.Text ?? string.Empty} ({q.ReasonForChange})"
                    : q.Text ?? string.Empty;
                var qLine = $"- [{q.Kind}] Target: {qTarget} | State: {(q.Closed ? "Closed" : "Open")} | Actor: {q.AssertedBy ?? "-"} | At: {FormatInstant(q.AssertedAt)} | Detail: {qDetail}";
                AppendWrappedLines(lines, PdfFontKind.Body, 9, qLine, maxChars: 96);
            }

            foreach (var v in casebook.Verifications)
            {
                var vLine = $"- [Verified] Target: {v.ObservationRef} (r{v.Revision?.ToString(CultureInfo.InvariantCulture) ?? "1"}) | State: {(v.Retracted ? "Retracted" : "Active")} | Actor: {v.VerifiedBy ?? "-"} | At: {FormatInstant(v.VerifiedAt)}";
                AppendWrappedLines(lines, PdfFontKind.Body, 9, vLine, maxChars: 96);
            }
        }

        lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, string.Empty));
        lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 11, "4. Scope Locks"));
        if (casebook.Locks.Count == 0)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, "No scope locks covering this enrollment."));
        }
        else
        {
            foreach (var lk in casebook.Locks)
            {
                var lockState = lk.Released is true ? "Released" : "InEffect";
                var lkLine = lk.Masked
                    ? $"- [masked ({lk.Mask ?? "NotPermitted"})]"
                    : $"- [{lk.Kind ?? "Lock"}] Scope: {lk.ScopeRef} | State: {lockState} | By: {lk.LockedBy ?? "-"} | Reason: {lk.ReasonForChange ?? "-"}";
                AppendWrappedLines(lines, PdfFontKind.Body, 9, lkLine, maxChars: 96);
            }
        }

        lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, string.Empty));
        lines.Add(new PdfStyledLine(PdfFontKind.Subheading, 11, "5. Electronic Signatures (21 CFR Part 11 Attestations)"));
        if (casebook.Attestations.Count == 0)
        {
            lines.Add(new PdfStyledLine(PdfFontKind.Body, 9, "No electronic signatures recorded on visible records."));
        }
        else
        {
            foreach (var att in casebook.Attestations)
            {
                var attLine = $"- {att.Ref} | Target: {att.TargetRef} | Meaning: {att.Meaning} | Signer: {att.SignerId} | Method: {att.Method} | Signed: {FormatInstant(att.SignedAt)} | Hash: {att.TargetContentHash}";
                AppendWrappedLines(lines, PdfFontKind.Mono, 8, attLine, maxChars: 102);
            }
        }

        return lines;
    }

    private static void AppendWrappedLines(
        List<PdfStyledLine> target,
        PdfFontKind font,
        int fontSize,
        string text,
        int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
        {
            target.Add(new PdfStyledLine(font, fontSize, text));
            return;
        }

        var remaining = text.AsSpan();
        var continuationIndent = "    ";
        var firstChunk = true;
        while (remaining.Length > 0)
        {
            var limit = firstChunk ? maxChars : Math.Max(20, maxChars - continuationIndent.Length);
            if (remaining.Length <= limit)
            {
                var finalLine = firstChunk ? remaining.ToString() : continuationIndent + remaining.ToString();
                target.Add(new PdfStyledLine(font, fontSize, finalLine));
                break;
            }

            var slice = remaining[..limit];
            var splitAt = slice.LastIndexOf(' ');
            if (splitAt <= limit / 3)
            {
                splitAt = limit;
            }

            var segment = remaining[..splitAt].TrimEnd().ToString();
            target.Add(new PdfStyledLine(font, fontSize, firstChunk ? segment : continuationIndent + segment));
            remaining = remaining[splitAt..].TrimStart();
            firstChunk = false;
        }
    }

    private static List<IReadOnlyList<PdfStyledLine>> PaginatePdfLines(
        IReadOnlyList<PdfStyledLine> lines,
        int maxLinesPerPage)
    {
        var pages = new List<IReadOnlyList<PdfStyledLine>>();
        for (var idx = 0; idx < lines.Count; idx += maxLinesPerPage)
        {
            var count = Math.Min(maxLinesPerPage, lines.Count - idx);
            var chunk = new List<PdfStyledLine>(count);
            for (var j = 0; j < count; j++)
            {
                chunk.Add(lines[idx + j]);
            }

            pages.Add(chunk);
        }

        if (pages.Count == 0)
        {
            pages.Add([new PdfStyledLine(PdfFontKind.Body, 10, "Empty casebook.")]);
        }

        return pages;
    }

    private static byte[] RenderPdf17Document(
        KernelCasebookResponse casebook,
        IReadOnlyList<IReadOnlyList<PdfStyledLine>> pages)
    {
        var metadata = new Cadence.Kernel.Abstractions.Documents.PdfA2BDocumentMetadata(
            Title: $"Participant Casebook - {casebook.SubjectCode}",
            Subject: $"Study {casebook.StudyCode} | SHA-256 {casebook.CasebookDigestSha256}",
            Author: "Cadence Clinical Kernel",
            Creator: "Cadence Clinical Kernel",
            Producer: casebook.Producer,
            CreatedAtUtc: casebook.GeneratedAt,
            FooterTemplate: $"Page {{page}} of {{total}} | Study: {casebook.StudyCode} | Subject: {casebook.SubjectCode} | SHA-256: {casebook.CasebookDigestSha256}");

        IReadOnlyList<IReadOnlyList<Cadence.Kernel.Abstractions.Documents.PdfA2BStyledLine>> mappedPages = pages
            .Select(static page => (IReadOnlyList<Cadence.Kernel.Abstractions.Documents.PdfA2BStyledLine>)page
                .Select(static line => new Cadence.Kernel.Abstractions.Documents.PdfA2BStyledLine(
                    line.Font switch
                    {
                        PdfFontKind.Heading => Cadence.Kernel.Abstractions.Documents.PdfA2BFontRole.Heading,
                        PdfFontKind.Subheading => Cadence.Kernel.Abstractions.Documents.PdfA2BFontRole.Subheading,
                        PdfFontKind.Mono => Cadence.Kernel.Abstractions.Documents.PdfA2BFontRole.Mono,
                        _ => Cadence.Kernel.Abstractions.Documents.PdfA2BFontRole.Body,
                    },
                    line.FontSize,
                    line.Text))
                .ToArray())
            .ToArray();

        return Cadence.Kernel.Abstractions.Documents.PdfA2BDocumentBuilder.BuildFromPages(metadata, mappedPages);
    }

}
