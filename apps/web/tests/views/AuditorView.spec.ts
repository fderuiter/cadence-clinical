import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import AuditorView from "../../src/views/AuditorView.vue";
import AuditChainVerificationBanner from "../../src/components/auditor/AuditChainVerificationBanner.vue";
import AuditorExportModal from "../../src/components/auditor/AuditorExportModal.vue";
import { auditorService } from "../../src/api/auditor";
import {
  ATTRIBUTED_AUDIT_EXPORT_HEADERS,
  clearAuditorQueryCache,
  correlateAuditEntriesWithReceipts,
  serializeAttributedAuditExport,
} from "../../src/composables/useAuditorQueries";
import { useAuditorStore } from "../../src/stores/auditor";

const SAMPLE_KERNEL_ENTRY = {
  id: "01944c8a-0000-7000-8000-00000000a001",
  sequence: 14820,
  action: "SIGN_CRF_VISIT",
  outcome: "SUCCEEDED",
  aggregate_type: "SubjectVisit",
  aggregate_id: "SUBJ-0042 / V3",
  aggregate_version: 3,
  actor_id: "dr.elena.vance@sponsor.org",
  delegated_client_id: null,
  activity_id: "act-14820",
  recorded_at: "2026-12-09T16:14:22Z",
  occurred_valid: "2026-12-09T16:14:20Z",
  reason_for_change:
    "Verified Week 12 Oncology Assessment against source chart.",
  changes: JSON.stringify({
    signature_id: "01944c8a-0000-7000-8000-000000008842",
    before: { visit_status: "COMPLETE" },
    after: { visit_status: "SIGNED" },
  }),
  hash: "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a",
  predecessor_hash:
    "7c8e9f0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6",
  hash_version: "sha256-v1",
};

const SAMPLE_RECEIPT = {
  signature_id: "01944c8a-0000-7000-8000-000000008842",
  signer_id: "dr.elena.vance@sponsor.org",
  signer_display_name: "Dr. Elena Vance",
  intent: "Approval",
  target_entity: "SubjectVisit",
  target_entity_key: "SUBJ-0042 / V3",
  target_revision: 3,
  record_digest:
    "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a",
  reason_for_change:
    "Verified Week 12 Oncology Assessment against source chart.",
  key_id: "kms-part11-2026-q4",
  signed_at_utc: "2026-12-09T16:14:22Z",
  signature_hash:
    "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
  verified: true,
};

const SAMPLE_INTEGRITY = {
  verified: true,
  status: "verified",
  message: "All 10 schema audit chains verified.",
  verified_count: 14820,
  latest_seal_sequence: 14820,
  merkle_root_sha256:
    "9f4c8b2e71a4d90c3f6e18b5a27d4c09e8f1b3a6c5d2e9f0a1b4c7d8e9f02e1a",
  verified_at_utc: "2026-12-09T16:30:00Z",
  schema_results: [
    {
      schema_name: "kernel",
      verified: true,
      status: "verified",
      verified_count: 14102,
      schema_merkle_root_sha256: "9f4c8b2e71a4d90c3f6e",
      failure_reason: null,
    },
    {
      schema_name: "assure",
      verified: true,
      status: "verified",
      verified_count: 718,
      schema_merkle_root_sha256: "5d1a9c0e71a4d90c3f6e",
      failure_reason: null,
    },
  ],
};

describe("AuditorView.vue & Assure Evidence / Part 11 Receipts (WORK-NFR-709, WORK-NFR-710)", () => {
  let pinia: ReturnType<typeof createPinia>;
  let auditorStore: ReturnType<typeof useAuditorStore>;

  beforeEach(() => {
    clearAuditorQueryCache();
    pinia = createPinia();
    setActivePinia(pinia);
    auditorStore = useAuditorStore();
    vi.spyOn(auditorService, "getExecutionIntegrity").mockResolvedValue(
      SAMPLE_INTEGRITY
    );
    vi.spyOn(auditorService, "getKernelAuditEvidence").mockResolvedValue({
      entries: [SAMPLE_KERNEL_ENTRY],
      next_sequence: null,
      latest_checkpoint: {
        checkpoint_id: "01944c8a-0000-7000-8000-00000000c001",
        tenant_id: "01944c8a-0000-7000-8000-000000000001",
        chain_id: "kernel-primary",
        entry_count: 14820,
        final_digest: "9f4c8b2e71a4",
        cutoff_at_utc: "2026-12-09T16:30:00Z",
        sealed_at_utc: "2026-12-09T16:30:00Z",
        sealed_by: "cadence-kernel-sealer",
        key_id: "kms-kernel-seal-2026",
        algorithm: "HMAC-SHA256",
        envelope_version: "v1",
        signature_base64: "c2VhbGVk",
      },
    });
    vi.spyOn(auditorService, "listSignatureReceipts").mockResolvedValue({
      items: [SAMPLE_RECEIPT],
      total_count: 1,
      limit: 100,
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearAuditorQueryCache();
  });

  it("renders live Kernel audit evidence and correlated Part 11 receipt via TanStack Query with zero Pinia server state and zero edit/delete controls", async () => {
    // Pinia store holds only ephemeral UI filter state (no clinical server arrays)
    expect("auditEvents" in auditorStore).toBe(false);
    expect("fetchAuditLogs" in auditorStore).toBe(false);

    const wrapper = mount(AuditorView, {
      global: {
        plugins: [pinia],
        stubs: { AuditorExportModal: true },
      },
    });
    await flushPromises();

    expect(auditorService.getKernelAuditEvidence).toHaveBeenCalledTimes(1);
    expect(auditorService.listSignatureReceipts).toHaveBeenCalledTimes(1);

    const banner = wrapper.find(".inspection-banner");
    expect(banner.exists()).toBe(true);
    expect(banner.text()).toContain("Regulatory Inspection Mode");
    expect(banner.text()).toContain("2026-12-31 23:59 UTC");

    expect(wrapper.text()).toContain("Regulatory Audit & Inspection Trail");
    expect(wrapper.text()).toContain("dr.elena.vance@sponsor.org");
    expect(wrapper.text()).toContain("Dr. Elena Vance");

    const editOrDeleteButtons = wrapper.findAll("button").filter((btn) => {
      const text = btn.text().toLowerCase();
      return (
        text.includes("edit") ||
        text.includes("delete") ||
        text.includes("remove") ||
        text.includes("create")
      );
    });
    expect(editOrDeleteButtons.length).toBe(0);
  });

  it("re-queries live Kernel audit evidence when the date filter changes", async () => {
    const wrapper = mount(AuditorView, {
      global: {
        plugins: [pinia],
        stubs: { AuditorExportModal: true },
      },
    });
    await flushPromises();

    const startDateInput = wrapper.find(".filter-start-date");
    expect(startDateInput.exists()).toBe(true);

    await startDateInput.setValue("2026-08-01");
    await startDateInput.trigger("change");
    await flushPromises();

    expect(auditorStore.filters.dateRange.start).toBe("2026-08-01");
    expect(auditorService.getKernelAuditEvidence).toHaveBeenLastCalledWith(
      expect.objectContaining({ from: "2026-08-01" })
    );
  });

  it("renders per-schema verification table and surfaces inline tamper diagnostics for failing schemas", () => {
    const wrapper = mount(AuditChainVerificationBanner, {
      props: {
        integrity: {
          verified: false,
          status: "tampered",
          message: "Hash mismatch detected in folio schema.",
          verified_count: 14819,
          latest_seal_sequence: 14820,
          broken_at_sequence: 14820,
          failure_reason: "SHA-256 chain link mismatch at sequence 14820",
          verified_at_utc: "2026-12-09T16:30:00Z",
          schema_results: [
            {
              schema_name: "kernel",
              verified: true,
              status: "verified",
              verified_count: 14102,
              schema_merkle_root_sha256: "9f4c8b2e71a4",
              failure_reason: null,
            },
            {
              schema_name: "folio",
              verified: false,
              status: "tampered",
              verified_count: 540,
              schema_merkle_root_sha256: "deadbeef0000",
              failure_reason: "One-byte tamper mismatch at sequence #14820",
            },
          ],
        },
        loading: false,
      },
    });

    const text = wrapper.text();
    expect(text).toContain("kernel");
    expect(text).toContain("folio");
    expect(text).toContain("One-byte tamper mismatch at sequence #14820");
    expect(wrapper.find('[role="alert"]').exists()).toBe(true);
  });

  it("exports all 23 required ALCOA+ and Part 11 signature receipt columns in CSV and JSON", () => {
    const correlated = correlateAuditEntriesWithReceipts(
      [SAMPLE_KERNEL_ENTRY],
      [SAMPLE_RECEIPT],
      14820
    );
    expect(ATTRIBUTED_AUDIT_EXPORT_HEADERS).toHaveLength(23);

    const csv = serializeAttributedAuditExport(correlated, "CSV", "UTC");
    const [headerLine, rowLine] = csv.split("\n");
    for (const col of ATTRIBUTED_AUDIT_EXPORT_HEADERS) {
      expect(headerLine).toContain(col);
    }
    expect(rowLine).toContain("Dr. Elena Vance");
    expect(rowLine).toContain("01944c8a-0000-7000-8000-000000008842");

    const parsedJson = JSON.parse(
      serializeAttributedAuditExport(correlated, "JSON", "America/New_York")
    );
    expect(parsedJson.display_timezone).toBe("America/New_York");
    expect(parsedJson.entries[0].signature_hash).toBe(
      SAMPLE_RECEIPT.signature_hash
    );
    expect(parsedJson.entries[0].record_digest).toBe(
      SAMPLE_RECEIPT.record_digest
    );
  });

  it("converges AuditorExportModal binder mode onto ClinicalSignatureModal with zero raw X-Sig-Token input", async () => {
    const wrapper = mount(AuditorExportModal, {
      props: { mode: "binder", defaultStudyCode: "ONC-2026-041" },
      global: {
        plugins: [pinia],
        stubs: { SignatureCaptureModal: true },
      },
    });

    expect(wrapper.text()).not.toContain("X-Sig-Token");
    expect(wrapper.text()).not.toContain("Dr. Elena Vance");

    await wrapper.find(".binder-primary-btn").trigger("click");
    await flushPromises();

    const sigModal = wrapper.findComponent({ name: "SignatureCaptureModal" });
    expect(sigModal.exists()).toBe(true);
    expect(sigModal.props("actionUrl")).toBe(
      "/api/v1/assure/inspection-binder"
    );
    expect(sigModal.props("attestation")).toEqual(
      expect.objectContaining({
        recordType: "ISO 19005-2 PDF/A-2b Binder",
        recordScope: "ONC-2026-041",
      })
    );
  });
});
