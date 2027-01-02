import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import AuditorView from "../src/views/AuditorView.vue";
import { auditorService } from "../src/api/auditor";
import { clearAuditorQueryCache } from "../src/composables/useAuditorQueries";

const STUDY_A_KEY = "01944c8a-0000-7000-8000-000000000041";
const STUDY_B_KEY = "01944c8a-0000-7000-8000-000000000012";

const BINDER_STUDY_A = {
  binder_id: "01944c8a-0000-7000-8000-00000000b001",
  binder_code: "ASSU-BND-ONC-01",
  tenant_id: "01944c8a-0000-7000-8000-000000000001",
  study_key: STUDY_A_KEY,
  study_code: "ONC-2026-041",
  format: "PDF/A-2b",
  ctq_factor_count: 10,
  capa_count: 2,
  open_capa_count: 1,
  is_study_locked: false,
  merkle_chain_valid: true,
  verified_audit_entries: 100,
  latest_kernel_seal_sequence: 100,
  merkle_root_sha256: "aaaa".repeat(16),
  binder_digest_sha256: "bbbb".repeat(16),
  signer_display_name: "Dr. Elena Vance",
  signature_receipt_id: "sig-a",
  signature_hash: "cccc".repeat(16),
  assembled_at_utc: "2026-12-09T16:28:00Z",
};

const BINDER_STUDY_B = {
  ...BINDER_STUDY_A,
  binder_id: "01944c8a-0000-7000-8000-00000000b002",
  binder_code: "ASSU-BND-CARD-02",
  study_key: STUDY_B_KEY,
  study_code: "CARD-2026-012",
};

describe("AuditorView embedded Persisted Inspection Binders study scoping", () => {
  beforeEach(() => {
    clearAuditorQueryCache();
    setActivePinia(createPinia());
    vi.spyOn(auditorService, "getExecutionIntegrity").mockResolvedValue({
      verified: true,
      status: "verified",
      message: "Verified",
      verified_count: 100,
      latest_seal_sequence: 100,
      merkle_root_sha256: "aaaa".repeat(16),
      verified_at_utc: "2026-12-09T16:30:00Z",
      schema_results: [],
    });
    vi.spyOn(auditorService, "getKernelAuditEvidence").mockResolvedValue({
      entries: [],
      next_sequence: null,
      latest_checkpoint: null,
    });
    vi.spyOn(auditorService, "listSignatureReceipts").mockResolvedValue({
      items: [],
      total_count: 0,
      limit: 100,
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    clearAuditorQueryCache();
  });

  it("passes the selected study key to listInspectionBinders and excludes other studies' binders when embedded", async () => {
    const listBindersSpy = vi
      .spyOn(auditorService, "listInspectionBinders")
      .mockResolvedValue({
        items: [BINDER_STUDY_A, BINDER_STUDY_B],
        total_count: 2,
        page: 1,
        page_size: 25,
      });

    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: "/assure/auditor", name: "auditor", component: AuditorView },
      ],
    });
    await router.push(
      `/assure/auditor?studyCode=ONC-2026-041&studyKey=${STUDY_A_KEY}`
    );
    await router.isReady();

    const wrapper = mount(AuditorView, {
      global: {
        plugins: [router],
        stubs: { AuditorExportModal: true },
      },
    });
    await flushPromises();

    await wrapper.find('[data-testid="tab-auditor-binders"]').trigger("click");
    await vi.dynamicImportSettled();
    await flushPromises();

    expect(listBindersSpy).toHaveBeenCalledWith(STUDY_A_KEY);
    expect(wrapper.text()).toContain("Study ONC-2026-041");
    expect(wrapper.text()).toContain("ASSU-BND-ONC-01");
    expect(wrapper.text()).not.toContain("ASSU-BND-CARD-02");
    wrapper.unmount();
  });
});
