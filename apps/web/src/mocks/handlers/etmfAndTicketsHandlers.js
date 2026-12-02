import { http, HttpResponse } from "msw";
import {
  decodeReasonHeader,
  readJsonBody,
  readRequiredReasonHeader,
} from "./shared.js";

const ETMF_EXT_MIMES = {
  ".pdf": "application/pdf",
  ".txt": "text/plain",
  ".doc": "application/msword",
  ".docx":
    "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
};
const ALLOWED_ETMF_MIMES = new Set(Object.values(ETMF_EXT_MIMES));
const ACTIVE_MARKUP_RE =
  /<(!doctype\s+(html|svg)|html|head|body|svg|script|iframe|object|embed)\b/i;

function decodeRegulatedEtmfSample(body) {
  const b64 = String(body.contentBase64 ?? body.content_base64 ?? "").trim();
  if (!b64) {
    return { sample: String(body.content ?? "") };
  }
  try {
    return { sample: atob(b64) };
  } catch {
    return { error: "content_base64 is not valid Base64." };
  }
}

function extractLowerExtension(filename) {
  const dotIdx = filename.lastIndexOf(".");
  return dotIdx >= 0 ? filename.slice(dotIdx).toLowerCase() : "";
}

function normalizeMimeValue(rawValue) {
  return String(rawValue ?? "")
    .split(";")[0]
    .trim()
    .toLowerCase();
}

function resolveRegulatedEtmfMime(body) {
  const filename = String(body.filename ?? "").trim();
  const ext = extractLowerExtension(filename);
  if (ext && !(ext in ETMF_EXT_MIMES)) {
    return {
      status: 415,
      error: `Unsupported document file extension '${ext}'.`,
    };
  }
  const declared = normalizeMimeValue(body.mimeType ?? body.mime_type);
  const mime = declared || ETMF_EXT_MIMES[ext] || "application/pdf";
  if (!ALLOWED_ETMF_MIMES.has(mime)) {
    return { status: 415, error: `Unsupported document MIME type '${mime}'.` };
  }
  if (ext && ETMF_EXT_MIMES[ext] !== mime) {
    return {
      status: 400,
      error: `Filename '${filename}' extension conflicts with MIME '${mime}'.`,
    };
  }
  return { mime };
}

function validateRegulatedEtmfUpload(rawBody) {
  const body = rawBody ?? {};
  const mimeCheck = resolveRegulatedEtmfMime(body);
  if (mimeCheck.error) {
    return mimeCheck;
  }
  const decoded = decodeRegulatedEtmfSample(body);
  if (decoded.error) {
    return { status: 400, error: decoded.error };
  }
  if (ACTIVE_MARKUP_RE.test(decoded.sample)) {
    return {
      status: 400,
      error: "Active HTML, SVG, or script payloads are not permitted.",
    };
  }
  if (
    mimeCheck.mime === "application/pdf" &&
    !decoded.sample.startsWith("%PDF-")
  ) {
    return {
      status: 400,
      error:
        "Documents declared as application/pdf or using a .pdf filename must begin with a valid '%PDF-' magic header.",
    };
  }
  return { mime: mimeCheck.mime, sample: decoded.sample };
}

function resolveSafeStoredMime(storedMime, bodyPayload) {
  const textPayload = String(bodyPayload);
  if (
    !ALLOWED_ETMF_MIMES.has(storedMime) ||
    ACTIVE_MARKUP_RE.test(textPayload)
  ) {
    return "application/octet-stream";
  }
  if (storedMime === "application/pdf" && !textPayload.startsWith("%PDF-")) {
    return "application/octet-stream";
  }
  return storedMime;
}

function buildDocumentContentResponse(docId, found) {
  const safeName =
    String(found.filename ?? "document.bin").replace(/[/\\]/g, "_") ||
    "document.bin";
  const bodyPayload =
    found.content ?? `%PDF-1.4 mock binary stream for ${docId}`;
  const storedMime = normalizeMimeValue(found.mime_type ?? "application/pdf");
  return new HttpResponse(bodyPayload, {
    status: 200,
    headers: {
      "Content-Type": resolveSafeStoredMime(storedMime, bodyPayload),
      "Content-Disposition": `attachment; filename="${safeName}"`,
      "X-Content-Type-Options": "nosniff",
      "Content-Security-Policy": "sandbox",
      "X-Content-SHA256": found.content_checksum ?? "0".repeat(64),
    },
  });
}

export function createEtmfAndTicketsHandlers(store) {
  return [
    http.get("*/api/v1/etmf/taxonomy", () =>
      HttpResponse.json({
        version: "DIA-TMF-v3.2.0",
        zones: [
          {
            code: "01",
            name: "Trial Management",
            artifacts: [{ code: "01.01.01", name: "Trial Master File Plan" }],
          },
          {
            code: "05",
            name: "Site Management",
            artifacts: [
              { code: "05.02.02", name: "Delegation of Authority Log" },
            ],
          },
        ],
      })
    ),
    http.get("*/api/v1/etmf/documents", ({ request }) => {
      const url = new URL(request.url);
      const studyId = url.searchParams.get("study_id");
      const siteId = url.searchParams.get("site_id");
      const zoneParam = url.searchParams.get("zone");
      const sectionParam = url.searchParams.get("section");
      const artifactCode = url.searchParams.get("artifact_code");

      const filtered = (store.state.etmfDocuments || []).filter((doc) => {
        if (studyId && doc.study_id && doc.study_id !== studyId) return false;
        if (siteId && doc.site_id !== siteId) return false;
        if (zoneParam && String(doc.zone) !== String(parseInt(zoneParam, 10))) {
          return false;
        }
        if (sectionParam && doc.section !== sectionParam) return false;
        if (artifactCode && doc.artifact_code !== artifactCode) return false;
        return true;
      });

      const summaries = filtered.map((doc) => {
        const summary = { ...doc };
        delete summary.content;
        delete summary.metadata_json;
        delete summary.metadataJson;
        delete summary.signature_manifestation;
        delete summary.signatureManifestation;
        delete summary.redaction_manifest_json;
        delete summary.redactionManifestJson;
        return summary;
      });

      return HttpResponse.json(summaries);
    }),
    http.get("*/api/v1/etmf/documents/:documentId/content", ({ params }) => {
      const docId = decodeURIComponent(String(params.documentId));
      const found = (store.state.etmfDocuments || []).find(
        (doc) => doc.id === docId
      );
      if (!found) {
        return HttpResponse.json(
          { error: `Document '${docId}' not found.` },
          { status: 404 }
        );
      }
      return buildDocumentContentResponse(docId, found);
    }),
    http.post(
      "*/api/v1/etmf/documents/:documentId/submit-qc",
      async ({ params, request }) => {
        const docId = decodeURIComponent(String(params.documentId));
        const body = await readJsonBody(request);
        const found = (store.state.etmfDocuments || []).find(
          (doc) => doc.id === docId
        );
        if (!found) {
          return HttpResponse.json(
            { error: `Document '${docId}' not found.` },
            { status: 404 }
          );
        }
        found.status = "TECHNICAL_QC";
        found.approval_status = "TECHNICAL_QC";
        found.reason_for_change =
          body?.reasonForChange ||
          body?.reason_for_change ||
          decodeReasonHeader(request) ||
          found.reason_for_change;
        return HttpResponse.json({ ...found });
      }
    ),
    http.get("*/api/v1/etmf/documents/:documentId", ({ params }) => {
      const docId = decodeURIComponent(String(params.documentId));
      const found = (store.state.etmfDocuments || []).find(
        (doc) => doc.id === docId
      );
      if (!found) {
        return HttpResponse.json(
          { error: `Document '${docId}' not found.` },
          { status: 404 }
        );
      }
      const detail = { ...found };
      delete detail.content;
      return HttpResponse.json(detail);
    }),
    http.get(
      "*/api/v1/etmf/documents/:documentId/watermark",
      ({ params }) =>
        new HttpResponse(
          `CONFIDENTIAL AUDITOR WATERMARKED COPY — Document ${decodeURIComponent(String(params.documentId))}`,
          {
            status: 200,
            headers: { "Content-Type": "text/plain; charset=utf-8" },
          }
        )
    ),
    http.post(
      "*/api/v1/etmf/documents/:documentId/sign-off",
      async ({ params, request }) => {
        const docId = decodeURIComponent(String(params.documentId));
        const body = await readJsonBody(request);
        return HttpResponse.json(store.signOffEtmfDocument(docId, body));
      }
    ),
    http.get("*/api/v1/etmf/audit-logs", () =>
      HttpResponse.json({
        items: store.state.etmfAuditLogs,
        total_count: store.state.etmfAuditLogs.length,
      })
    ),
    http.get("*/api/v1/etmf/completeness", ({ request }) => {
      const url = new URL(request.url);
      const firstDoc = store.state.etmfDocuments[0];
      return HttpResponse.json({
        study_id: url.searchParams.get("study_id") || "DEMO-01",
        milestone: url.searchParams.get("milestone") || "INITIATION",
        site_id: url.searchParams.get("site_id") || null,
        is_complete: true,
        present_count: 1,
        expected_count: 1,
        present_artifacts: ["Protocol"],
        per_artifact_detail: [
          {
            artifact_type: "Protocol",
            scope: "study",
            status: "PRESENT",
            document_id: firstDoc?.id || "doc-demo-01",
            version_index: firstDoc?.version_index ?? 1.0,
          },
        ],
      });
    }),
    http.get("*/api/v1/etmf/intelligence/qc-queue", () =>
      HttpResponse.json(store.listEtmfQcQueue())
    ),
    http.post("*/api/v1/etmf/intelligence/classify", async ({ request }) => {
      const body = await readJsonBody(request);
      return HttpResponse.json({
        document_id: null,
        filename: body?.filename || "document.pdf",
        mime_type: body?.mimeType || body?.mime_type || "application/pdf",
        sha256_hash: "sha256-demo-classified",
        confidence_tier: "HIGH",
        qc_recommendation: "AUTO_CLASSIFY",
        primary_classification: {
          zone: 5,
          section: "05.02",
          artifact_code: "05.02.01",
          artifact_type: "FDA Form 1572",
          confidence: 0.98,
        },
        alternative_candidates: [],
      });
    }),
    http.post("*/api/v1/etmf/ingest", async ({ request }) => {
      const body = await readJsonBody(request);
      const check = validateRegulatedEtmfUpload(body);
      if (check.error) {
        return HttpResponse.json(
          { error: check.error },
          { status: check.status }
        );
      }
      return HttpResponse.json(
        store.ingestEtmfDocument(
          {
            ...body,
            mime_type: check.mime,
            content: body?.content ?? check.sample,
          },
          decodeReasonHeader(request)
        ),
        { status: 201 }
      );
    }),
    http.post("*/api/v1/etmf/intelligence/stage-qc", async ({ request }) => {
      const body = await readJsonBody(request);
      const check = validateRegulatedEtmfUpload(body);
      if (check.error) {
        return HttpResponse.json(
          { error: check.error },
          { status: check.status }
        );
      }
      return HttpResponse.json(
        store.stageEtmfQcDocument({
          ...body,
          mime_type: check.mime,
          content: body?.content ?? check.sample,
        }),
        { status: 201 }
      );
    }),
    http.post(
      "*/api/v1/etmf/intelligence/qc-review/:docId",
      async ({ params, request }) => {
        const docId = decodeURIComponent(String(params.docId));
        const body = await readJsonBody(request);
        return HttpResponse.json(
          store.reviewEtmfQcDocument(docId, body, decodeReasonHeader(request))
        );
      }
    ),
    http.get("*/api/v1/etmf/export-jobs", () => HttpResponse.json([])),
    http.post("*/api/v1/etmf/documents/export", async ({ request }) => {
      const body = await readJsonBody(request);
      const studyId = body?.study_id || "CADENCE-101";
      const totalDocs = store.state.etmfDocuments.length;
      return HttpResponse.json(
        {
          job_id: "EXP-DEMO-101",
          study_id: studyId,
          status: "COMPLETED",
          progress_percentage: 100,
          processed_documents: totalDocs,
          total_documents: totalDocs,
          created_at: "2026-08-02T12:00:00Z",
          expires_at: "2026-08-03T12:00:00Z",
          download_url: "/api/v1/etmf/export-jobs/EXP-DEMO-101/download", // pragma: allowlist secret
        },
        { status: 202 }
      );
    }),
    http.get("*/api/v1/etmf/export-jobs/:jobId", ({ params }) => {
      const totalDocs = store.state.etmfDocuments.length;
      return HttpResponse.json({
        job_id: String(params.jobId || "EXP-DEMO-101"),
        study_id: "CADENCE-101",
        status: "COMPLETED",
        progress_percentage: 100,
        processed_documents: totalDocs,
        total_documents: totalDocs,
        created_at: "2026-08-02T12:00:00Z",
        expires_at: "2026-08-03T12:00:00Z",
        download_url: `/api/v1/etmf/export-jobs/${encodeURIComponent(String(params.jobId || "EXP-DEMO-101"))}/download`,
      });
    }),
    http.get("*/api/v1/execution/audit/integrity", () =>
      HttpResponse.json({
        verified: true,
        message:
          "All sequential block hashes, Merkle roots, and historical data logs are intact and structurally unbroken.",
      })
    ),
    http.get("*/api/v1/notifications", () =>
      HttpResponse.json([
        {
          id: "notif-demo-01",
          title: "Open Query on SUBJ-1001 Baseline Vital Signs",
          severity: "INFO",
          status: "OPEN",
          version_index: 1,
          created_at: "2026-08-02T11:00:00Z",
        },
      ])
    ),
    http.get("*/api/v1/tickets", ({ request }) => {
      const url = new URL(request.url);
      return HttpResponse.json(
        store.listTickets({
          status: url.searchParams.get("status") || undefined,
          category: url.searchParams.get("category") || undefined,
          assigned_queue: url.searchParams.get("assigned_queue") || undefined,
          study_id: url.searchParams.get("study_id") || undefined,
          site_id: url.searchParams.get("site_id") || undefined,
          subject_id: url.searchParams.get("subject_id") || undefined,
          search: url.searchParams.get("search") || undefined,
        })
      );
    }),
    http.post("*/api/v1/tickets", async ({ request }) => {
      const decodedReason = readRequiredReasonHeader(request);
      const body = await readJsonBody(request);
      const result = store.createTicket(body, decodedReason);
      if (result.invalid) {
        return HttpResponse.json(result.problem, { status: 400 });
      }
      return HttpResponse.json(result.data, { status: 201 });
    }),
    http.get("*/api/v1/tickets/:ticketId", ({ params }) => {
      const found = store.getTicket(
        decodeURIComponent(String(params.ticketId))
      );
      if (!found) {
        return HttpResponse.json(
          {
            title: "Ticket not found",
            status: 404,
            detail: `No ticket exists for ${params.ticketId}.`,
          },
          { status: 404 }
        );
      }
      return HttpResponse.json(found);
    }),
  ];
}
