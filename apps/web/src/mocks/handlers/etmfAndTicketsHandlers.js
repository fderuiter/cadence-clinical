import { http, HttpResponse } from "msw";
import {
  decodeReasonHeader,
  readJsonBody,
  readRequiredReasonHeader,
} from "./shared.js";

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
      return new HttpResponse(
        found.content || `%PDF-1.4 mock binary stream for ${docId}`,
        {
          status: 200,
          headers: {
            "Content-Type": found.mime_type || "application/pdf",
            "X-Content-SHA256": found.content_checksum || "0".repeat(64),
          },
        }
      );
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
    http.post("*/api/v1/etmf/intelligence/stage-qc", async ({ request }) => {
      const body = await readJsonBody(request);
      return HttpResponse.json(store.stageEtmfQcDocument(body), {
        status: 201,
      });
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
    http.get("*/api/v1/core/audit/integrity", () =>
      HttpResponse.json({
        verified: true,
        status: "verified",
        message:
          "All sequential block hashes, RFC 6962 Merkle roots, and Kernel seals are intact and structurally unbroken.",
        verified_count: 14820, // deid-ignore
        latest_seal_sequence: 14820, // deid-ignore
        merkle_root_sha256:
          "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a", // pragma: allowlist secret
        verified_at_utc: "2026-12-09T16:30:00Z",
        broken_at_sequence: null,
        failure_reason: null,
        kernel_entries_verified: 14102, // deid-ignore
        assure_entries_verified: 718,
      })
    ),
    http.get("*/api/v1/assure/inspection-binders", () => {
      const items = [
        {
          binder_id: "01944c8a-0000-7000-8000-00000000b014",
          binder_code: "ASSU-BND-0014",
          tenant_id: "01944c8a-0000-7000-8000-000000000001",
          study_key: "01944c8a-0000-7000-8000-000000000041",
          study_code: "ONC-2026-041",
          format: "PDF/A-2b",
          ctq_factor_count: 12,
          capa_count: 4,
          open_capa_count: 0,
          is_study_locked: true,
          merkle_chain_valid: true,
          verified_audit_entries: 14820, // deid-ignore
          latest_kernel_seal_sequence: 14820, // deid-ignore
          merkle_root_sha256:
            "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a", // pragma: allowlist secret
          binder_digest_sha256:
            "7c8e9f0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6", // pragma: allowlist secret
          signer_display_name: "Dr. Elena Vance",
          signature_receipt_id: "01944c8a-0000-7000-8000-00000000e014",
          signature_hash:
            "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90", // pragma: allowlist secret
          assembled_at_utc: "2026-12-09T16:28:00Z",
        },
        {
          binder_id: "01944c8a-0000-7000-8000-00000000b013",
          binder_code: "ASSU-BND-0013",
          tenant_id: "01944c8a-0000-7000-8000-000000000001",
          study_key: "01944c8a-0000-7000-8000-000000000041",
          study_code: "ONC-2026-041",
          format: "PDF/A-2b",
          ctq_factor_count: 12,
          capa_count: 4,
          open_capa_count: 0,
          is_study_locked: true,
          merkle_chain_valid: true,
          verified_audit_entries: 13910, // deid-ignore
          latest_kernel_seal_sequence: 13910, // deid-ignore
          merkle_root_sha256:
            "5d1a9c0e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f04a2b", // pragma: allowlist secret
          binder_digest_sha256:
            "4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d", // pragma: allowlist secret
          signer_display_name: "Dr. Elena Vance",
          signature_receipt_id: "01944c8a-0000-7000-8000-00000000e013",
          signature_hash:
            "b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90a1", // pragma: allowlist secret
          assembled_at_utc: "2026-11-24T14:12:00Z",
        },
        {
          binder_id: "01944c8a-0000-7000-8000-00000000b012",
          binder_code: "ASSU-BND-0012",
          tenant_id: "01944c8a-0000-7000-8000-000000000001",
          study_key: "01944c8a-0000-7000-8000-000000000041",
          study_code: "ONC-2026-041",
          format: "PDF/A-2b",
          ctq_factor_count: 11,
          capa_count: 3,
          open_capa_count: 0,
          is_study_locked: true,
          merkle_chain_valid: true,
          verified_audit_entries: 12405, // deid-ignore
          latest_kernel_seal_sequence: 12405, // deid-ignore
          merkle_root_sha256:
            "2b7f4a1c71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f08c11", // pragma: allowlist secret
          binder_digest_sha256:
            "1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f809", // pragma: allowlist secret
          signer_display_name: "Dr. Elena Vance",
          signature_receipt_id: "01944c8a-0000-7000-8000-00000000e012",
          signature_hash:
            "c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2", // pragma: allowlist secret
          assembled_at_utc: "2026-10-15T19:05:00Z",
        },
      ];
      return HttpResponse.json({
        items,
        total_count: items.length,
        page: 1,
        page_size: 25,
      });
    }),
    http.post("*/api/v1/assure/inspection-binder", async ({ request }) => {
      const sigToken = request.headers.get("X-Sig-Token");
      if (!sigToken || !sigToken.trim()) {
        return HttpResponse.json(
          { error: "21 CFR Part 11 single-use X-Sig-Token is required." },
          { status: 403 }
        );
      }
      const body = await request.json().catch(() => ({}));
      return HttpResponse.json(
        {
          binder_id: "01944c8a-0000-7000-8000-00000000b015",
          binder_code: "ASSU-BND-0015",
          tenant_id: "01944c8a-0000-7000-8000-000000000001",
          study_key: body.study_key || "01944c8a-0000-7000-8000-000000000041",
          study_code: body.study_code || "ONC-2026-041",
          format: "PDF/A-2b",
          ctq_factor_count: 12,
          capa_count: 4,
          open_capa_count: 0,
          is_study_locked: true,
          merkle_chain_valid: true,
          verified_audit_entries: 14821, // deid-ignore
          latest_kernel_seal_sequence: 14820, // deid-ignore
          merkle_root_sha256:
            "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a", // pragma: allowlist secret
          binder_digest_sha256:
            "9a8b7c6d5e4f302192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f809", // pragma: allowlist secret
          signer_display_name: body.signer_display_name || "Dr. Elena Vance",
          signature_receipt_id: "01944c8a-0000-7000-8000-00000000e015",
          signature_hash:
            "d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3", // pragma: allowlist secret
          assembled_at_utc: "2026-12-09T16:35:00Z",
        },
        { status: 201 }
      );
    }),
    http.get(
      "*/api/v1/assure/inspection-binders/:binderId/verify",
      ({ params }) => {
        const binderId = String(params.binderId || "");
        const code = binderId.endsWith("b013")
          ? "ASSU-BND-0013"
          : binderId.endsWith("b012")
            ? "ASSU-BND-0012"
            : "ASSU-BND-0014";
        const seal = binderId.endsWith("b013")
          ? 13910 // deid-ignore
          : binderId.endsWith("b012")
            ? 12405 // deid-ignore
            : 14820; // deid-ignore
        const digest =
          "7c8e9f0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6"; // pragma: allowlist secret
        return HttpResponse.json({
          verified: true,
          binder_id: binderId,
          binder_code: code,
          pdf_sha256_valid: true,
          signature_receipt_valid: true,
          merkle_proofs_valid: true,
          kernel_seal_anchor_valid: true,
          csa_manifest_valid: true,
          expected_pdf_sha256: digest,
          actual_pdf_sha256: digest,
          latest_kernel_seal_sequence: seal,
          signer_display_name: "Dr. Elena Vance",
          verified_at_utc: "2026-12-09T16:30:00Z",
          failure_reason: null,
        });
      }
    ),
    http.get(
      "*/api/v1/assure/inspection-binders/:binderId/download",
      ({ params }) => {
        const binderId = String(params.binderId || "ASSU-BND-0014");
        const pdfStub =
          "%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n% Cadence Clinical Archival PDF/A-2b Demo Payload\n%%EOF\n"; // deid-ignore
        return new HttpResponse(pdfStub, {
          status: 200,
          headers: {
            "Content-Type": "application/pdf",
            "Content-Disposition": `attachment; filename="${binderId}.pdf"`,
            "X-Content-SHA256":
              "7c8e9f0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6", // pragma: allowlist secret
          },
        });
      }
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
