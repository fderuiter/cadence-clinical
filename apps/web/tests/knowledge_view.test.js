import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { mount, flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { router } from "../src/router/index.js";
import { useAuthStore } from "../src/stores/auth.js";
import { signInAs } from "./helpers/signIn.js";
import KnowledgeView from "../src/views/KnowledgeView.vue";
import AppShell from "../src/components/AppShell.vue";
import {
  DEFAULT_CATEGORIES,
  DEFAULT_CONTEXTUAL_SOPS,
  DEFAULT_MOCK_ARTICLES,
  knowledgeService,
} from "../src/api/knowledge.js";

// These tests cover screens that are hidden until their .NET backend exists
// (#4829), so they treat every screen as available.
vi.mock("../src/router/availability", async (importOriginal) => ({
  ...(await importOriginal()),
  isScreenAvailable: () => true,
}));
// The offline DEFAULT_MOCK_ARTICLES only hold the eCRF and MDR SOPs, neither of
// which is filed under Regulatory & Quality Compliance or mentions MedDRA. The
// category and search tests below need articles that do, so they serve this
// wider catalogue from the mocked listArticles.
const REGULATORY_ARTICLE = DEFAULT_CONTEXTUAL_SOPS["/audit"].primary_article;
const MEDDRA_CODING_ARTICLE = {
  id: "art-coding-sop",
  title: "SOP-DM-510: MedDRA & WHODrug Medical Coding Conventions",
  slug: "sop-dm-510-meddra-whodrug-coding",
  status: "PUBLISHED",
  version_index: 1,
  version_label: "1.0",
  tags: ["coding", "dictionary", "data-management"],
  category_id: "cat-data-management",
  category_name: "Data Management & Coding",
  author_user_id: "data_manager",
  last_edited_by: "data_manager",
  approved_by: "qa_director",
  created_at: "2026-01-20T09:00:00Z",
  updated_at: "2026-06-01T11:15:00Z",
  body_markdown: "## Adverse event and concomitant medication coding",
  body_html: "<h2>Adverse event and concomitant medication coding</h2>",
};
const EXTENDED_ARTICLE_CATALOGUE = [
  ...DEFAULT_MOCK_ARTICLES.filter((a) => a.id !== REGULATORY_ARTICLE.id),
  REGULATORY_ARTICLE,
  MEDDRA_CODING_ARTICLE,
];

// Mock knowledge API service
vi.mock("../src/api/knowledge.js", async (importOriginal) => {
  const actual = await importOriginal();
  return {
    ...actual,
    knowledgeService: {
      resolveContextualHelp: vi.fn((params) =>
        Promise.resolve(
          actual.getFallbackContextualHelp(params?.route, params?.persona)
        )
      ),
      listArticles: vi.fn(() =>
        Promise.resolve([...actual.DEFAULT_MOCK_ARTICLES])
      ),
      getArticle: vi.fn((articleId) => {
        const found = actual.DEFAULT_MOCK_ARTICLES.find(
          (a) => a.id === articleId || a.slug === articleId
        );
        return Promise.resolve(found ? { ...found } : null);
      }),
      listCategories: vi.fn(() =>
        Promise.resolve([...actual.DEFAULT_CATEGORIES])
      ),
      createCategory: vi.fn((payload) =>
        Promise.resolve({
          id: `cat-mock-${Date.now()}`,
          name: payload.name,
          slug: payload.slug,
          description: payload.description,
          persona_visibility: payload.persona_visibility || [],
          is_deleted: false,
          created_at: new Date().toISOString(),
        })
      ),
      createArticle: vi.fn((payload) =>
        Promise.resolve({
          id: `art-mock-${Date.now()}`,
          title: payload.title,
          slug: payload.slug,
          status: "DRAFT",
          version_index: 1,
          version_label: payload.version_label || "0.1",
          category_id: payload.category_id || "cat-clinical-ops",
          category_name: "Clinical Operations",
          study_scope: payload.study_scope || null,
          site_scope: payload.site_scope || null,
          curriculum_id: payload.curriculum_id || null,
          assigned_training_count: 0,
          tags: payload.tags || [],
          author_user_id: "admin.user",
          last_edited_by: "admin.user",
          approved_by: null,
          created_at: new Date().toISOString(),
          updated_at: new Date().toISOString(),
          body_markdown: payload.body_markdown || "",
          body_html: `<p>${payload.body_markdown || ""}</p>`,
        })
      ),
      updateArticleDraft: vi.fn((id, payload) =>
        Promise.resolve({
          id,
          title: payload.title,
          status: "DRAFT",
          version_index: 1,
          version_label: "0.1",
          category_id: payload.category_id,
          category_name: "Clinical Operations",
          tags: payload.tags || [],
          body_markdown: payload.body_markdown || "",
          body_html: `<p>${payload.body_markdown || ""}</p>`,
          updated_at: new Date().toISOString(),
        })
      ),
      submitArticleReview: vi.fn((id) => {
        const found =
          actual.DEFAULT_MOCK_ARTICLES.find((a) => a.id === id) ||
          actual.DEFAULT_MOCK_ARTICLES[0];
        return Promise.resolve({
          ...found,
          status: "IN_REVIEW",
          updated_at: new Date().toISOString(),
        });
      }),
      approveArticle: vi.fn((id) => {
        const found =
          actual.DEFAULT_MOCK_ARTICLES.find((a) => a.id === id) ||
          actual.DEFAULT_MOCK_ARTICLES[0];
        return Promise.resolve({
          ...found,
          status: "APPROVED",
          approved_by: "qa_approver",
          updated_at: new Date().toISOString(),
        });
      }),
      rejectArticle: vi.fn((id) => {
        const found =
          actual.DEFAULT_MOCK_ARTICLES.find((a) => a.id === id) ||
          actual.DEFAULT_MOCK_ARTICLES[0];
        return Promise.resolve({
          ...found,
          status: "REJECTED",
          updated_at: new Date().toISOString(),
        });
      }),
      publishArticle: vi.fn((id, payload) => {
        const found =
          actual.DEFAULT_MOCK_ARTICLES.find((a) => a.id === id) ||
          actual.DEFAULT_MOCK_ARTICLES[0];
        return Promise.resolve({
          ...found,
          status: "PUBLISHED",
          version_label: payload.version_label || "2.0",
          assigned_training_count: found?.curriculum_id ? 3 : 0,
          updated_at: new Date().toISOString(),
        });
      }),
      verifyKnowledgeSignature: vi.fn(() =>
        Promise.resolve({
          sig_token: "sig-tok-knowledge-01",
          expires_at: "2026-11-30T23:59:59Z",
          jti: "jti-knowledge-01",
        })
      ),
      listCurricula: vi.fn(() =>
        Promise.resolve([
          {
            id: "curr-onc-202",
            title: "STUDY-ONC-202 Core Protocol Training",
            study_id: "STUDY-ONC-202",
            status: "ACTIVE",
          },
        ])
      ),
      transitionArticle: vi.fn((id, payload) => {
        const found =
          actual.DEFAULT_MOCK_ARTICLES.find((a) => a.id === id) ||
          actual.DEFAULT_MOCK_ARTICLES[0];
        return Promise.resolve({
          ...found,
          status: payload.target_status,
          updated_at: new Date().toISOString(),
        });
      }),
      listArticleVersions: vi.fn((id) =>
        Promise.resolve([
          {
            id: `ver-${id}-1`,
            version_index: 1,
            version_label: "1.0",
            status_at_snapshot: "PUBLISHED",
            is_locked: true,
            created_by: "admin.user",
            created_at: new Date().toISOString(),
            reason_for_change: "Initial version",
          },
        ])
      ),
      getArticleAuditLog: vi.fn((id) =>
        Promise.resolve([
          {
            id: `audit-${id}-1`,
            event_type: "CREATED",
            actor_user_id: "admin.user",
            target_status: "DRAFT",
            version_label: "0.1",
            reason_for_change: "Initial creation",
            sha256_hash: "sha256:abcd1234ef5678",
            created_at: new Date().toISOString(),
          },
        ])
      ),
    },
  };
});

describe("Knowledge Hub Browser View (Issue #4331)", () => {
  let pinia;
  let authStore;

  beforeEach(() => {
    vi.stubEnv("VITE_DEMO_MODE", "true");
    pinia = createPinia();
    setActivePinia(pinia);
    authStore = useAuthStore();

    // Sponsor Admins may view every persona's workspace; switching the view
    // never changes the token roles.
    signInAs(authStore, ["Sponsor Admin"], { username: "admin.user" });
    authStore.switchPersona("super_admin");

    vi.clearAllMocks();
  });

  afterEach(() => {
    vi.unstubAllEnvs();
  });

  describe("1. Component Mounting & Header Architecture", () => {
    it("mounts KnowledgeView and displays regulatory badges and KPI metric cards", async () => {
      const wrapper = mount(KnowledgeView, {
        global: {
          plugins: [pinia, router],
        },
      });
      await flushPromises();

      expect(wrapper.find(".view-title").text()).toContain(
        "Knowledge & Support Hub"
      );
      expect(wrapper.text()).toContain("21 CFR Part 11");
      expect(wrapper.text()).toContain("ICH GCP E6(R3)");
      expect(wrapper.text()).toContain("GxP Controlled Documents");

      // Verify metric cards
      const statCards = wrapper.findAll(".stat-card");
      expect(statCards.length).toBe(4);
      expect(wrapper.text()).toContain("Total SOPs & Guides");
      expect(wrapper.text()).toContain("Active Published SOPs");
      expect(wrapper.text()).toContain("Under Four-Eyes Review");
      expect(wrapper.text()).toContain("Working Draft Revisions");
    });

    it("displays admin authoring buttons for super_admin and hides them for non-admin personas", async () => {
      // Super Admin
      authStore.switchPersona("super_admin");
      const superWrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();
      expect(superWrapper.find("#btn-create-article").exists()).toBe(true);
      expect(superWrapper.find("#btn-create-category").exists()).toBe(true);

      // Site Coordinator / CRC
      authStore.switchPersona("site_crc");
      const crcWrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();
      expect(crcWrapper.find("#btn-create-article").exists()).toBe(false);
      expect(crcWrapper.find("#btn-create-category").exists()).toBe(false);
    });
  });

  describe("2. Interactive Category Sidebar & Persona Filtering", () => {
    it("displays all categories for super_admin persona", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const categoryButtons = wrapper.findAll(".category-item-btn");
      // 1 "All Categories" + categories
      expect(categoryButtons.length).toBeGreaterThanOrEqual(
        DEFAULT_CATEGORIES.length + 1
      );
      expect(wrapper.text()).toContain("Clinical Operations");
      expect(wrapper.text()).toContain("Study Authoring & MDR");
      expect(wrapper.text()).toContain("Regulatory & Quality Compliance");
    });

    it("filters categories visible to site_crc persona", async () => {
      authStore.switchPersona("site_crc");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // site_crc should see Clinical Operations and Site Monitoring, but not Study Authoring & MDR
      const visibleText = wrapper.find(".category-list").text();
      expect(visibleText).toContain("Clinical Operations");
      expect(visibleText).toContain("Site Monitoring & CTMS");
      expect(visibleText).not.toContain("Study Authoring & MDR");
    });

    it("filters categories visible to auditor persona", async () => {
      authStore.switchPersona("auditor");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const visibleText = wrapper.find(".category-list").text();
      expect(visibleText).toContain("Regulatory & Quality Compliance");
      expect(visibleText).not.toContain("Site Monitoring & CTMS");
    });

    it("filters articles list when category is selected", async () => {
      knowledgeService.listArticles.mockResolvedValueOnce([
        ...EXTENDED_ARTICLE_CATALOGUE,
      ]);
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Click on Regulatory & Quality Compliance category
      const regCategoryBtn = wrapper
        .findAll(".category-item-btn")
        .find((btn) => btn.text().includes("Regulatory & Quality Compliance"));
      expect(regCategoryBtn).toBeDefined();
      await regCategoryBtn.trigger("click");
      await flushPromises();

      // Verify articles shown belong to regulatory compliance
      const cards = wrapper.findAll(".article-card");
      expect(cards.length).toBeGreaterThan(0);
      cards.forEach((card) => {
        expect(card.text()).toContain("Regulatory & Quality Compliance");
      });
    });
  });

  describe("3. Live Search & Tag Filtering", () => {
    it("filters articles dynamically when typing in search input", async () => {
      knowledgeService.listArticles.mockResolvedValueOnce([
        ...EXTENDED_ARTICLE_CATALOGUE,
      ]);
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const searchInput = wrapper.find("#knowledge-search-input");
      await searchInput.setValue("MedDRA");
      await flushPromises();

      const cards = wrapper.findAll(".article-card");
      expect(cards.length).toBe(1);
      expect(cards[0].text()).toContain("MedDRA & WHODrug");

      // Clear search
      await wrapper.find(".btn-clear-search").trigger("click");
      await flushPromises();
      expect(wrapper.findAll(".article-card").length).toBeGreaterThan(1);
    });

    it("filters articles by clicking tag chips", async () => {
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const tagChips = wrapper.findAll(".tag-chip");
      const ecrfChip = tagChips.find((c) => c.text().includes("#ecrf"));
      if (ecrfChip) {
        await ecrfChip.trigger("click");
        await flushPromises();
        const cards = wrapper.findAll(".article-card");
        cards.forEach((card) => {
          expect(card.text().toLowerCase()).toContain("ecrf");
        });
      }
    });

    it("filters articles by lifecycle status filter dropdown", async () => {
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const statusSelect = wrapper.find("#status-filter-select");
      await statusSelect.setValue("IN_REVIEW");
      await flushPromises();

      const cards = wrapper.findAll(".article-card");
      cards.forEach((card) => {
        expect(card.text()).toContain("IN_REVIEW");
      });
    });
  });

  describe("4. Article Reader & GxP Inspection Tabs", () => {
    it("renders formatted Markdown/HTML, tags, version, and author metadata", async () => {
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Select first article
      const firstCard = wrapper.find(".article-card");
      await firstCard.trigger("click");
      await flushPromises();

      const reader = wrapper.find("#knowledge-reader-pane");
      expect(reader.find(".reader-article-title").exists()).toBe(true);
      expect(reader.find(".status-pill").exists()).toBe(true);
      expect(reader.find(".badge-version-lg").exists()).toBe(true);
      expect(reader.find(".reader-author-row").text()).toContain("Author:");
      expect(reader.find("#sop-prose-viewer").exists()).toBe(true);
      expect(reader.find("#sop-prose-viewer ol li").exists()).toBe(true);
    });

    it("compiles Markdown fallback into numbered <ol><li> steps and escapes raw HTML tags when body_html is absent", async () => {
      knowledgeService.listArticles.mockResolvedValueOnce([
        {
          id: "art-md-only",
          title: "SOP-SAFE-999: Markdown Fallback Verification",
          slug: "sop-safe-999-markdown-fallback",
          category_id: "cat-clinical-ops",
          category_name: "Clinical Operations",
          status: "PUBLISHED",
          version_label: "1.0",
          version_index: 1,
          author_user_id: "lead_clinical_ops",
          tags: ["ecrf", "safety"],
          body_markdown:
            "## Purpose & Scope\nInspect <img src=x onerror=alert(1)> safely.\n\n## Mandatory Steps\n1. Confirm `SUBJ-1001` eligibility.\n2. Record audit reason.",
          body_html: "",
          created_at: "2026-02-01T10:00:00Z", // deid-ignore: synthetic test timestamp
        },
      ]);

      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      await wrapper.find(".article-card").trigger("click");
      await flushPromises();

      const prose = wrapper.find("#sop-prose-viewer");
      expect(prose.html()).not.toContain("<img");
      expect(prose.html()).toContain("&lt;img src=x onerror=alert(1)&gt;");
      expect(prose.findAll("ol li").length).toBe(2);
      expect(prose.find("#purpose-and-scope").exists()).toBe(true);
      expect(prose.find("#mandatory-steps").exists()).toBe(true);
    });

    it("switches to Version History tab and loads snapshots table", async () => {
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const firstCard = wrapper.find(".article-card");
      await firstCard.trigger("click");
      await flushPromises();

      const versionTabBtn = wrapper
        .findAll(".reader-tab-btn")
        .find((btn) => btn.text().includes("Version History"));
      await versionTabBtn.trigger("click");
      await flushPromises();

      expect(wrapper.find("#sop-versions-viewer").exists()).toBe(true);
      expect(wrapper.text()).toContain("Immutable Snapshot Versions");
    });

    it("switches to 21 CFR Part 11 Audit Trail tab and displays ledger entries", async () => {
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      const firstCard = wrapper.find(".article-card");
      await firstCard.trigger("click");
      await flushPromises();

      const auditTabBtn = wrapper
        .findAll(".reader-tab-btn")
        .find((btn) => btn.text().includes("Audit Trail"));
      await auditTabBtn.trigger("click");
      await flushPromises();

      expect(wrapper.find("#sop-audit-viewer").exists()).toBe(true);
      expect(wrapper.text()).toContain(
        "21 CFR Part 11 Electronic Audit Ledger"
      );
    });
  });

  describe("5. Admin Authoring Controls & Lifecycle State Machine", () => {
    it("opens Create Article modal and adds new working draft", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      await wrapper.find("#btn-create-article").trigger("click");
      await flushPromises();
      expect(wrapper.find("#create-art-modal-title").exists()).toBe(true);

      // Fill in form
      await wrapper
        .find("#new-art-title")
        .setValue("SOP-SAF-305: Safety Signal Detection");
      await wrapper.find("#new-art-slug").setValue("sop-saf-305-safety-signal");
      await wrapper
        .find("#new-art-body")
        .setValue("## Purpose\nSafety signal detection SOP.");
      await wrapper.find("#new-art-reason").setValue("Initial draft creation");

      await wrapper.vm.handleCreateArticle();
      await flushPromises();

      // Verify article was added
      expect(wrapper.text()).toContain("SOP-SAF-305: Safety Signal Detection");
    });

    it("submits a DRAFT article for peer review (DRAFT -> IN_REVIEW)", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Find draft article
      const draftCard = wrapper
        .findAll(".article-card")
        .find((card) => card.text().includes("DRAFT"));
      if (draftCard) {
        await draftCard.trigger("click");
        await flushPromises();

        const submitBtn = wrapper.find("#btn-submit-review");
        expect(submitBtn.exists()).toBe(true);
        await submitBtn.trigger("click");
        await flushPromises();

        // Reason modal appears
        expect(wrapper.find("#reason-modal-title").text()).toContain(
          "Submit Draft"
        );
        await wrapper
          .find("#action-reason-input")
          .setValue("Draft completed and ready for review");
        await wrapper.vm.executeActionWithReason();
        await flushPromises();

        expect(wrapper.find("#knowledge-reader-pane").text()).toContain(
          "IN_REVIEW"
        );
      }
    });

    it("approves an article in IN_REVIEW status (IN_REVIEW -> APPROVED)", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Filter or find in-review article
      await wrapper.find("#status-filter-select").setValue("IN_REVIEW");
      await flushPromises();
      const inReviewCard = wrapper.find(".article-card");
      if (inReviewCard.exists()) {
        await inReviewCard.trigger("click");
        await flushPromises();

        const approveBtn = wrapper.find("#btn-approve-article");
        expect(approveBtn.exists()).toBe(true);
        await approveBtn.trigger("click");
        await flushPromises();

        expect(wrapper.find("#reason-modal-title").text()).toContain(
          "Approve Article"
        );
        await wrapper
          .find("#action-reason-input")
          .setValue("Verified compliant");
        await wrapper.vm.executeActionWithReason();
        await flushPromises();

        expect(wrapper.find("#knowledge-reader-pane").text()).toContain(
          "APPROVED"
        );
      }
    });

    it("publishes an APPROVED article (APPROVED -> PUBLISHED)", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      await wrapper.find("#status-filter-select").setValue("APPROVED");
      await flushPromises();
      const approvedCard = wrapper.find(".article-card");
      if (approvedCard.exists()) {
        await approvedCard.trigger("click");
        await flushPromises();

        const publishBtn = wrapper.find("#btn-publish-article");
        expect(publishBtn.exists()).toBe(true);
        await publishBtn.trigger("click");
        await flushPromises();

        expect(wrapper.find("#reason-modal-title").text()).toContain(
          "Publish Approved SOP"
        );
        await wrapper.find("#action-version-label").setValue("2.0");
        await wrapper
          .find("#action-reason-input")
          .setValue("Formal regulatory publication");
        await wrapper.vm.executeActionWithReason();
        await flushPromises();

        expect(wrapper.find("#knowledge-reader-pane").text()).toContain(
          "PUBLISHED"
        );
      }
    });

    it("opens Create Category modal and creates a new category", async () => {
      authStore.switchPersona("super_admin");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      await wrapper.find("#btn-create-category").trigger("click");
      await flushPromises();
      expect(wrapper.find("#create-cat-modal-title").exists()).toBe(true);

      await wrapper
        .find("#new-cat-name")
        .setValue("Safety & Pharmacovigilance");
      await wrapper.find("#new-cat-slug").setValue("safety-pharmacovigilance");
      await wrapper
        .find("#new-cat-desc")
        .setValue("Safety intake and reporting procedures.");
      await wrapper.vm.handleCreateCategory();
      await flushPromises();

      expect(wrapper.find(".category-list").text()).toContain(
        "Safety & Pharmacovigilance"
      );
    });
  });

  describe("6. Persona Switcher Verification Across All 8 Roles", () => {
    const personas = [
      { key: "super_admin", roleName: "Super Admin" },
      { key: "sponsor_designer", roleName: "Sponsor Designer" },
      { key: "site_crc", roleName: "Site CRC" },
      { key: "site_investigator", roleName: "Principal Investigator" },
      { key: "cra_monitor", roleName: "CRA Monitor" },
      { key: "data_manager", roleName: "Data Manager" },
      { key: "safety_officer", roleName: "Safety Officer" },
      { key: "auditor", roleName: "Auditor" },
    ];

    personas.forEach(({ key, roleName }) => {
      it(`renders gracefully and maintains role-aware boundaries for ${roleName} (${key})`, async () => {
        authStore.switchPersona(key);
        const wrapper = mount(KnowledgeView, {
          global: { plugins: [pinia, router] },
        });
        await flushPromises();

        expect(wrapper.find(".view-title").exists()).toBe(true);
        expect(wrapper.find(".knowledge-sidebar").exists()).toBe(true);
        expect(wrapper.find(".article-list-panel").exists()).toBe(true);
        expect(wrapper.find(".article-reader-pane").exists()).toBe(true);

        const sponsorAuthorPersonas = new Set([
          "super_admin",
          "sponsor_designer",
          "data_manager",
          "safety_officer",
        ]);
        if (sponsorAuthorPersonas.has(key)) {
          expect(wrapper.find("#btn-create-article").exists()).toBe(true);
        } else {
          expect(wrapper.find("#btn-create-article").exists()).toBe(false);
          expect(wrapper.find("#admin-authoring-toolbar").exists()).toBe(false);
        }
      });
    });
  });

  describe("7. Global AppShell Integration & Route Navigation", () => {
    it("exposes SOP & knowledge guidance from the unified AppShell header without a legacy sidebar", async () => {
      authStore.isAuthenticated = true;
      const shellWrapper = mount(AppShell, {
        global: {
          plugins: [pinia, router],
        },
      });
      await flushPromises();

      expect(shellWrapper.find(".app-sidebar").exists()).toBe(false);
      const helpBtn = shellWrapper.find("#btn-contextual-help-trigger");
      expect(helpBtn.exists()).toBe(true);
      expect(helpBtn.text()).toContain("Help & SOPs");
    });

    it("verifies router configuration includes /knowledge route", () => {
      const route = router.getRoutes().find((r) => r.path === "/knowledge");
      expect(route).toBeDefined();
      expect(route.name).toBe("knowledge");
      expect(route.meta.requiresAuth).toBe(true);
    });
  });

  describe("8. Live Build Mode (VITE_DEMO_MODE=false)", () => {
    beforeEach(() => {
      vi.stubEnv("VITE_DEMO_MODE", "false");
    });

    it("enforces study/site scoping without participant filter, four-eyes self-approval block, Part 11 step-up sig_token verification, and linked curriculum training assignment in live mode", async () => {
      // Remove unused Participant Scope filter while preserving Study + Site scope filters
      signInAs(authStore, ["sponsor_dm"], { username: "dm.author" });
      authStore.switchPersona("data_manager");

      const globalPublished = {
        id: "art-live-global",
        slug: "sop-global-100",
        title: "SOP-GLB-100: Global Electronic Signature Governance",
        status: "PUBLISHED",
        version_index: 1,
        version_label: "1.0",
        category_id: "cat-regulatory-compliance",
        category_name: "Regulatory & Quality Compliance",
        study_scope: null,
        site_scope: null,
        curriculum_id: null,
        assigned_training_count: 0,
        tags: ["part-11"],
        author_user_id: "qa.lead",
        last_edited_by: "qa.lead",
        approved_by: "reg.director",
        created_at: "2026-11-01T10:00:00Z",
        updated_at: "2026-11-01T10:00:00Z",
        body_markdown: "## Global SOP\nApplies to all studies.",
        body_html: "<h2>Global SOP</h2><p>Applies to all studies.</p>",
      };
      const studyScopedInReview = {
        id: "art-live-onc-202",
        slug: "sop-onc-202-dosing",
        title: "SOP-ONC-202: Site 101 Infusion Verification",
        status: "IN_REVIEW",
        version_index: 2,
        version_label: "1.1",
        category_id: "cat-clinical-ops",
        category_name: "Clinical Operations",
        study_scope: "STUDY-ONC-202",
        site_scope: "SITE-101",
        curriculum_id: "curr-onc-202",
        assigned_training_count: 0,
        tags: ["dosing", "infusion"],
        author_user_id: "dm.author",
        last_edited_by: "dm.author",
        approved_by: null,
        created_at: "2026-11-10T10:00:00Z",
        updated_at: "2026-11-11T10:00:00Z",
        body_markdown: "## Infusion Verification\nVerify pump rate.",
        body_html: "<h2>Infusion Verification</h2><p>Verify pump rate.</p>",
      };
      const otherStudySop = {
        ...studyScopedInReview,
        id: "art-live-cardio-303",
        slug: "sop-cardio-303",
        title: "SOP-CARDIO-303: Telemetry Lead Placement",
        study_scope: "STUDY-CARDIO-303",
        site_scope: "SITE-999",
      };

      knowledgeService.listArticles.mockImplementation(async (params = {}) => {
        const all = [globalPublished, studyScopedInReview, otherStudySop];
        return all.filter((art) => {
          const studyOk =
            !params.studyId ||
            !art.study_scope ||
            art.study_scope === params.studyId;
          const siteOk =
            !params.siteId ||
            !art.site_scope ||
            art.site_scope === params.siteId;
          return studyOk && siteOk;
        });
      });
      knowledgeService.getArticle.mockImplementation(async (id) => {
        return (
          [globalPublished, studyScopedInReview, otherStudySop].find(
            (a) => a.id === id
          ) || globalPublished
        );
      });

      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Participant scope filter is removed; Study & Site scope filters remain active
      expect(wrapper.find("#knowledge-subject-filter").exists()).toBe(false);
      expect(wrapper.find("#knowledge-study-filter").exists()).toBe(true);
      expect(wrapper.find("#knowledge-site-filter").exists()).toBe(true);

      // Sponsor governance roles see live SOP authoring controls and lifecycle status filters
      expect(wrapper.find("#btn-create-article").exists()).toBe(true);
      expect(wrapper.find("#btn-create-category").exists()).toBe(true);
      const statusOptions = wrapper
        .find("#status-filter-select")
        .findAll("option")
        .map((o) => o.element.value);
      expect(statusOptions).toEqual([
        "ALL",
        "PUBLISHED",
        "IN_REVIEW",
        "APPROVED",
        "DRAFT",
        "REJECTED",
        "SUPERSEDED",
        "ARCHIVED",
      ]);

      // Apply Study + Site filter -> global + matching scoped SOP returned, other study SOP excluded
      await wrapper.find("#knowledge-study-filter").setValue("STUDY-ONC-202");
      await wrapper.find("#knowledge-site-filter").setValue("SITE-101");
      await flushPromises();

      expect(knowledgeService.listArticles).toHaveBeenLastCalledWith(
        expect.objectContaining({
          studyId: "STUDY-ONC-202",
          siteId: "SITE-101",
        })
      );
      expect(wrapper.text()).toContain("SOP-GLB-100");
      expect(wrapper.text()).toContain("SOP-ONC-202");
      expect(wrapper.text()).not.toContain("SOP-CARDIO-303");

      // Select IN_REVIEW SOP authored by dm.author -> four-eyes self-approval block enforced
      const inReviewCard = wrapper
        .findAll(".article-card")
        .find((c) => c.text().includes("SOP-ONC-202"));
      await inReviewCard.trigger("click");
      await flushPromises();

      expect(wrapper.find("#four-eyes-self-block-notice").exists()).toBe(true);
      expect(
        wrapper.find("#btn-approve-article").attributes("disabled")
      ).toBeDefined();

      // Switch to an independent second sponsor reviewer (safety_officer / protocol_reviewer)
      signInAs(authStore, ["protocol_reviewer"], {
        username: "qa.independent",
      });
      authStore.switchPersona("safety_officer");
      await flushPromises();

      expect(wrapper.find("#four-eyes-self-block-notice").exists()).toBe(false);
      expect(
        wrapper.find("#btn-approve-article").attributes("disabled")
      ).toBeUndefined();

      // Approve via Part 11 step-up signature re-authentication
      knowledgeService.approveArticle.mockResolvedValueOnce({
        ...studyScopedInReview,
        status: "APPROVED",
        version_index: 3,
        approved_by: "qa.independent",
      });
      await wrapper.find("#btn-approve-article").trigger("click");
      await flushPromises();

      await wrapper
        .find("#action-signature-password")
        .setValue("ValidStepUp!123");
      await wrapper
        .find("#action-reason-input")
        .setValue("Independent QA four-eyes review completed");
      await wrapper.vm.executeActionWithReason();
      await flushPromises();

      expect(knowledgeService.verifyKnowledgeSignature).toHaveBeenCalledWith(
        expect.objectContaining({
          password: "ValidStepUp!123", // pragma: allowlist secret
          operation: "approve",
          articleId: "art-live-onc-202",
        })
      );
      expect(knowledgeService.approveArticle).toHaveBeenCalledWith(
        "art-live-onc-202",
        expect.objectContaining({
          sig_token: "sig-tok-knowledge-01",
          expected_version_index: 2,
          reason_for_change: "Independent QA four-eyes review completed",
        })
      );

      // Publish linked curriculum SOP -> verifies sig_token + displays PENDING training assignment count
      knowledgeService.verifyKnowledgeSignature.mockResolvedValueOnce({
        sig_token: "sig-tok-publish-02",
      });
      knowledgeService.publishArticle.mockResolvedValueOnce({
        ...studyScopedInReview,
        status: "PUBLISHED",
        version_index: 4,
        version_label: "2.0",
        approved_by: "qa.independent",
        assigned_training_count: 4,
      });

      await wrapper.find("#btn-publish-article").trigger("click");
      await flushPromises();
      await wrapper.find("#action-version-label").setValue("2.0");
      await wrapper
        .find("#action-signature-password")
        .setValue("ValidStepUp!123");
      await wrapper
        .find("#action-reason-input")
        .setValue("Authorized GxP SOP release and site staff training");
      await wrapper.vm.executeActionWithReason();
      await flushPromises();

      expect(knowledgeService.verifyKnowledgeSignature).toHaveBeenCalledWith(
        expect.objectContaining({
          password: "ValidStepUp!123", // pragma: allowlist secret
          operation: "publish",
          articleId: "art-live-onc-202",
        })
      );
      expect(knowledgeService.publishArticle).toHaveBeenCalledWith(
        "art-live-onc-202",
        expect.objectContaining({
          version_label: "2.0",
          sig_token: "sig-tok-publish-02",
          expected_version_index: 3,
          reason_for_change:
            "Authorized GxP SOP release and site staff training",
        })
      );
      expect(wrapper.find("#linked-curriculum-callout").text()).toContain(
        "Assigned PENDING read-and-acknowledge training to 4 delegated study staff member(s)."
      );
    });

    it("passes active persona to live category/article queries for safety_officer and site_investigator and loads versions & audit-log", async () => {
      authStore.switchPersona("safety_officer");
      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      expect(knowledgeService.listCategories).toHaveBeenCalledWith({
        persona: "safety_officer",
      });
      expect(knowledgeService.listArticles).toHaveBeenCalledWith(
        expect.objectContaining({ persona: "safety_officer" })
      );
      expect(wrapper.find(".category-list").text()).toContain(
        "Clinical Operations"
      );
      expect(wrapper.find(".category-list").text()).toContain(
        "Regulatory & Quality Compliance"
      );

      // Switch persona to site_investigator and confirm live reload
      authStore.switchPersona("site_investigator");
      await flushPromises();
      expect(knowledgeService.listCategories).toHaveBeenCalledWith({
        persona: "site_investigator",
      });

      // Select the first visible SOP article, then switch reader tabs to Version History and Audit Trail
      await wrapper.find(".article-card").trigger("click");
      await flushPromises();

      const tabs = wrapper.findAll(".reader-tab-btn");
      const versionsTab = tabs.find((t) =>
        t.text().includes("Version History")
      );
      const auditTab = tabs.find((t) =>
        t.text().includes("Part 11 Audit Trail")
      );
      expect(versionsTab).toBeDefined();
      expect(auditTab).toBeDefined();

      await versionsTab.trigger("click");
      await flushPromises();
      expect(knowledgeService.listArticleVersions).toHaveBeenCalled();
      expect(wrapper.find("#knowledge-reader-pane").text()).toContain("Locked");

      await auditTab.trigger("click");
      await flushPromises();
      expect(knowledgeService.getArticleAuditLog).toHaveBeenCalled();
      expect(
        wrapper.find("#knowledge-reader-pane .hash-code").attributes("title")
      ).toBe("sha256:abcd1234ef5678");
    });

    it("hydrates summary-only directory cards via getArticle, caches hydrated bodies, and preserves counts during server search", async () => {
      const summaryA = {
        id: "art-sum-ops",
        slug: "sop-ops-summary",
        title: "SOP-OPS-100: Site Initiation Checklist",
        status: "PUBLISHED",
        version_index: 2,
        version_label: "2.0",
        category_id: "cat-clinical-ops",
        category_name: "Clinical Operations",
        tags: ["initiation", "ecrf"],
        author_user_id: "ops.lead",
        created_at: "2026-11-01T10:00:00Z",
        updated_at: "2026-11-02T10:00:00Z",
        body_markdown: null,
        body_html: null,
      };
      const summaryB = {
        id: "art-sum-reg",
        slug: "sop-reg-summary",
        title: "SOP-REG-200: Essential Document Retention",
        status: "IN_REVIEW",
        version_index: 1,
        version_label: "0.9",
        category_id: "cat-regulatory-compliance",
        category_name: "Regulatory & Quality Compliance",
        tags: ["tmf", "retention"],
        author_user_id: "qa.lead",
        created_at: "2026-10-20T10:00:00Z",
        updated_at: "2026-10-21T10:00:00Z",
        body_markdown: null,
        body_html: null,
      };

      knowledgeService.listArticles.mockImplementation(async (params = {}) => {
        if (params?.q) {
          // Simulate server SQL match against summaryB's active body text ("archival-vault-token")
          return params.q.toLowerCase().includes("archival-vault")
            ? [summaryB]
            : [];
        }
        return [summaryA, summaryB];
      });

      knowledgeService.getArticle.mockImplementation(async (articleId) => {
        if (articleId === "art-sum-ops") {
          return {
            ...summaryA,
            body_markdown: "## Site Initiation\n1. Confirm IRB approval.",
            body_html:
              '<h2 id="site-initiation">Site Initiation</h2><ol><li>Confirm IRB approval.</li></ol>',
          };
        }
        return {
          ...summaryB,
          body_markdown:
            "## Retention\n1. Store records in archival-vault-token.",
          body_html:
            '<h2 id="retention">Retention</h2><ol><li>Store records in archival-vault-token.</li></ol>',
        };
      });

      const wrapper = mount(KnowledgeView, {
        global: { plugins: [pinia, router] },
      });
      await flushPromises();

      // Auto-selected summaryA was hydrated via getArticle
      expect(knowledgeService.getArticle).toHaveBeenCalledTimes(1);
      expect(knowledgeService.getArticle).toHaveBeenCalledWith("art-sum-ops");
      expect(wrapper.find("#sop-prose-viewer").html()).toContain(
        "Confirm IRB approval."
      );

      // Selecting summaryB hydrates via getArticle; re-selecting summaryA uses cache
      const initialCards = wrapper.findAll(".article-card");
      expect(initialCards).toHaveLength(2);
      await initialCards[1].trigger("click");
      await flushPromises();
      expect(knowledgeService.getArticle).toHaveBeenCalledTimes(2);
      expect(knowledgeService.getArticle).toHaveBeenCalledWith("art-sum-reg");
      expect(wrapper.find("#sop-prose-viewer").html()).toContain(
        "Store records in archival-vault-token."
      );

      await initialCards[0].trigger("click");
      await flushPromises();
      expect(knowledgeService.getArticle).toHaveBeenCalledTimes(2);

      // Server-backed search matches body-only term while keeping KPI, category, and tag counts accurate
      knowledgeService.listArticles.mockClear();
      await wrapper
        .find("#knowledge-search-input")
        .setValue("archival-vault-token");
      await flushPromises();

      expect(knowledgeService.listArticles).toHaveBeenCalledTimes(1);
      expect(knowledgeService.listArticles).toHaveBeenCalledWith(
        expect.objectContaining({
          status: "ALL",
          q: "archival-vault-token",
        })
      );
      const searchedCards = wrapper.findAll(".article-card");
      expect(searchedCards).toHaveLength(1);
      expect(searchedCards[0].text()).toContain("SOP-REG-200");

      // Total/Published/In-Review/Draft stat cards, category counts, and tag chips still reflect full persona directory
      const statValues = wrapper
        .findAll(".stat-value")
        .map((el) => el.text().trim());
      expect(statValues).toEqual(["2", "1", "1", "0"]);
      expect(wrapper.find(".category-list").text()).toContain(
        "All Categories2"
      );
      expect(wrapper.find(".tag-chips-scroll").text()).toContain("initiation");
      expect(wrapper.find(".tag-chips-scroll").text()).toContain("retention");
    });
  });
});
