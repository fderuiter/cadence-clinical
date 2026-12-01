import "fake-indexeddb/auto";
import { describe, it, expect, beforeEach, afterEach, vi } from "vitest";
import { nextTick } from "vue";
import { getFocusableElements } from "ui";
import {
  initializeApp,
  unmountApp,
  state,
  showView,
  startQuestionnaire,
  validateActiveQuestionnaire,
  confirmCancelQuestionnaire,
  verifyAndSubmitSignature,
  openSignatureModal,
  closeSignatureModal,
  openReconsentModal,
  requestPINReset,
} from "../src/index.js";
import { tabs } from "../src/router/routes.js";
import { useSessionStore } from "../src/stores/session.js";
import {
  initSessionKey,
  clearSessionKey,
  setActiveUserId,
  saveDraft,
  getDraft,
  clearAllSubmissions,
} from "../src/sync-queue.js";

const settle = async () => {
  await nextTick();
  await new Promise((resolve) => setTimeout(resolve, 25));
  await nextTick();
};

describe("Subject Portal Focus Traps, Closed Drawer Inertness, and 6-Tab Navigation", () => {
  beforeEach(async () => {
    window.__MOCK_TEST_ENV__ = true;
    globalThis.fetch = vi.fn().mockResolvedValue({
      ok: true,
      json: () => Promise.resolve([]),
    });
    document.body.innerHTML = `<div id="app"></div>`;
    state.session.isDemoMode = true;
    state.session.isOfflineMode = true;
    state.currentView = "view-tasks";
    state.isSyncDrawerOpen = false;
    state.signatureModalOpen = false;
    state.reconsentModalOpen = false;
    await initializeApp();
    await settle();
  });

  afterEach(() => {
    const session = useSessionStore();
    session.pinSetup.isOpen = false;
    session.pinUnlock.isOpen = false;
    state.isSyncDrawerOpen = false;
    state.signatureModalOpen = false;
    state.reconsentModalOpen = false;
    unmountApp();
  });

  it("hides closed SyncDrawer and scrim from keyboard tabbing and assistive technology, and traps/restores focus when opened", async () => {
    const trigger = document.getElementById("btn-global-sync-drawer");
    const drawer = document.querySelector(".global-drawer");
    const overlay = document.querySelector(".global-drawer-overlay");

    expect(drawer.hasAttribute("inert")).toBe(true);
    expect(drawer.getAttribute("aria-hidden")).toBe("true");
    expect(drawer.getAttribute("aria-modal")).toBeNull();
    expect(overlay.hasAttribute("inert")).toBe(true);
    expect(overlay.getAttribute("aria-hidden")).toBe("true");
    expect(getFocusableElements(drawer)).toEqual([]);

    trigger.focus();
    expect(document.activeElement).toBe(trigger);

    trigger.click();
    await settle();

    expect(state.isSyncDrawerOpen).toBe(true);
    expect(drawer.hasAttribute("inert")).toBe(false);
    expect(drawer.getAttribute("aria-hidden")).toBeNull();
    expect(drawer.getAttribute("aria-modal")).toBe("true");
    expect(drawer.contains(document.activeElement)).toBe(true);

    const focusables = getFocusableElements(drawer);
    expect(focusables.length).toBeGreaterThanOrEqual(2);
    const firstEl = focusables[0];
    const lastEl = focusables[focusables.length - 1];

    lastEl.focus();
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Tab",
        bubbles: true,
        cancelable: true,
      })
    );
    expect(document.activeElement).toBe(firstEl);

    firstEl.focus();
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Tab",
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      })
    );
    expect(document.activeElement).toBe(lastEl);

    // Escape closes the drawer and restores focus to the trigger button
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();

    expect(state.isSyncDrawerOpen).toBe(false);
    expect(drawer.hasAttribute("inert")).toBe(true);
    expect(document.activeElement).toBe(trigger);
  });

  it("traps focus inside mandatory PinSetupModal and PinUnlockModal while blocking Escape dismissal", async () => {
    const session = useSessionStore();

    session.pinSetup.isOpen = true;
    await settle();

    const setupModal = document.getElementById("portal-pin-setup-modal");
    expect(setupModal).not.toBeNull();
    expect(setupModal.contains(document.activeElement)).toBe(true);

    const setupEsc = new KeyboardEvent("keydown", {
      key: "Escape",
      bubbles: true,
      cancelable: true,
    });
    document.dispatchEvent(setupEsc);
    await settle();
    expect(setupEsc.defaultPrevented).toBe(true);
    expect(session.pinSetup.isOpen).toBe(true);

    session.pinSetup.isOpen = false;
    await settle();

    session.pinUnlock.isOpen = true;
    await settle();

    const unlockModal = document.getElementById("portal-pin-unlock-modal");
    expect(unlockModal).not.toBeNull();
    expect(unlockModal.contains(document.activeElement)).toBe(true);

    const unlockEsc = new KeyboardEvent("keydown", {
      key: "Escape",
      bubbles: true,
      cancelable: true,
    });
    document.dispatchEvent(unlockEsc);
    await settle();
    expect(unlockEsc.defaultPrevented).toBe(true);
    expect(session.pinUnlock.isOpen).toBe(true);
  });

  it("clears typed 21 CFR Part 11 credentials immediately when SignatureModal or ReconsentModal is dismissed with Escape", async () => {
    const trigger = document.getElementById("btn-global-sync-drawer");
    trigger.focus();

    openSignatureModal({ vssbp: "120" }, false);
    await settle();

    const signModal = document.getElementById("portal-sign-modal");
    const signPw = document.getElementById("sign-password");
    expect(state.signatureModalOpen).toBe(true);
    expect(signModal.contains(document.activeElement)).toBe(true);

    signPw.value = "SuperSecretPin123!";
    signPw.dispatchEvent(new Event("input", { bubbles: true }));

    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();

    expect(state.signatureModalOpen).toBe(false);
    expect(signPw.value).toBe("");
    expect(document.activeElement).toBe(trigger);

    // Verify ReconsentModal Escape credential wiping as well
    trigger.focus();
    openReconsentModal();
    await settle();

    const reconsentPw = document.getElementById("reconsent-sign-password");
    expect(state.reconsentModalOpen).toBe(true);
    state.reconsentForm.password = "AmendmentSecret456!"; // pragma: allowlist secret
    await nextTick();
    expect(reconsentPw.value).toBe("AmendmentSecret456!");

    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();

    expect(state.reconsentModalOpen).toBe(false);
    expect(state.reconsentForm.password).toBe("");
    expect(document.activeElement).toBe(trigger);

    // Also verify standalone DOM #portal-sign-modal traps Tab and Escape via trapTabFocus when Vue shell is unmounted
    unmountApp();
    document.body.innerHTML = `
      <button id="standalone-trigger" type="button">Sign</button>
      <div id="portal-sign-modal" style="display: none;">
        <select id="sign-reason"></select>
        <textarea id="sign-reason-custom"></textarea>
        <input id="sign-username" type="text" />
        <input id="sign-password" type="password" />
        <button id="btn-modal-cancel" type="button">Cancel</button>
        <button id="btn-modal-sign" type="submit">Confirm</button>
      </div>
    `;
    const standaloneTrigger = document.getElementById("standalone-trigger");
    standaloneTrigger.focus();
    openSignatureModal("epro");

    const standaloneModal = document.getElementById("portal-sign-modal");
    const standaloneFocusables = getFocusableElements(standaloneModal);
    expect(document.activeElement).toBe(standaloneFocusables[0]);

    const lastStandalone =
      standaloneFocusables[standaloneFocusables.length - 1];
    lastStandalone.focus();
    window.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Tab",
        bubbles: true,
        cancelable: true,
      })
    );
    expect(document.activeElement).toBe(standaloneFocusables[0]);

    window.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    expect(state.signatureModalOpen).toBe(false);
    expect(document.activeElement).toBe(standaloneTrigger);
  });

  it("routes SignatureModal focus restoration through ClinicalModal without stripping page-owned or nested-overlay inert state", async () => {
    const activeView = document.querySelector(".portal-view.active");
    expect(activeView).not.toBeNull();

    // 1. Page-owned inert container around initiating trigger must remain inert on close
    const pageInertZone = document.createElement("div");
    pageInertZone.id = "page-owned-inert-zone";
    pageInertZone.setAttribute("inert", "");
    if ("inert" in HTMLElement.prototype) {
      pageInertZone.inert = true;
    }
    const inertTrigger = document.createElement("button");
    inertTrigger.id = "btn-inert-zone-trigger";
    inertTrigger.type = "button";
    inertTrigger.textContent = "Locked Action";
    pageInertZone.appendChild(inertTrigger);
    activeView.appendChild(pageInertZone);

    state.initiatingButton = inertTrigger;
    openSignatureModal("epro");
    await settle();
    expect(state.signatureModalOpen).toBe(true);

    closeSignatureModal();
    await settle();

    expect(state.signatureModalOpen).toBe(false);
    expect(pageInertZone.hasAttribute("inert")).toBe(true);
    if ("inert" in HTMLElement.prototype) {
      expect(pageInertZone.inert).toBe(true);
    }
    expect(document.activeElement).not.toBe(inertTrigger);
    expect(document.activeElement?.closest?.("[inert]") ?? null).toBeNull();
    pageInertZone.remove();

    // 2. Parent modal overlay (ReconsentModal) open -> SignatureModal opened on top -> closing SignatureModal preserves background inert and restores focus inside ReconsentModal
    const bgTrigger = document.getElementById("btn-global-sync-drawer");
    expect(bgTrigger).not.toBeNull();

    state.pendingReconsent = {
      template_id: "tpl-nested-reconsent",
      version_index: 2,
      title: "Protocol Amendment v2",
      clauses: [],
      comprehension_questions: [],
    };
    openReconsentModal();
    await settle();

    const reconsentModal = document.getElementById("portal-reconsent-modal");
    const reconsentPw = document.getElementById("reconsent-sign-password");
    expect(state.reconsentModalOpen).toBe(true);
    expect(bgTrigger.closest("[inert]")).not.toBeNull();

    // 2a. Opened from a control inside the parent overlay
    reconsentPw.focus();
    expect(document.activeElement).toBe(reconsentPw);

    openSignatureModal("consent");
    await settle();
    expect(state.signatureModalOpen).toBe(true);

    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();

    expect(state.signatureModalOpen).toBe(false);
    expect(state.reconsentModalOpen).toBe(true);
    expect(bgTrigger.closest("[inert]")).not.toBeNull();
    expect(reconsentModal.closest("[inert]")).toBeNull();
    expect(document.activeElement).toBe(reconsentPw);

    // 2b. Stale initiatingButton in inert background while parent overlay remains open
    state.initiatingButton = bgTrigger;
    openSignatureModal("consent");
    await settle();
    expect(state.signatureModalOpen).toBe(true);

    closeSignatureModal();
    await settle();

    expect(state.signatureModalOpen).toBe(false);
    expect(state.reconsentModalOpen).toBe(true);
    expect(bgTrigger.closest("[inert]")).not.toBeNull();
    expect(document.activeElement).not.toBe(bgTrigger);
    expect(reconsentModal.contains(document.activeElement)).toBe(true);

    state.reconsentModalOpen = false;
    await settle();
    expect(bgTrigger.closest("[inert]")).toBeNull();

    // 3. SignatureModal opened from background -> nested modal (ReconsentModal) opened on top -> closing SignatureModal preserves top modal focus and background inertness
    bgTrigger.focus();
    openSignatureModal("consent");
    await settle();
    expect(state.signatureModalOpen).toBe(true);

    openReconsentModal();
    await settle();
    const reopenedReconsentModal = document.getElementById(
      "portal-reconsent-modal"
    );
    expect(state.reconsentModalOpen).toBe(true);
    expect(reopenedReconsentModal).not.toBeNull();
    expect(reopenedReconsentModal.contains(document.activeElement)).toBe(true);

    closeSignatureModal();
    await settle();

    expect(state.signatureModalOpen).toBe(false);
    expect(state.reconsentModalOpen).toBe(true);
    expect(bgTrigger.closest("[inert]")).not.toBeNull();
    expect(reopenedReconsentModal.contains(document.activeElement)).toBe(true);

    state.reconsentModalOpen = false;
    state.pendingReconsent = null;
    await settle();
  });

  it("traps focus inside QuestionnaireView cancel confirmation dialog and restores focus on Escape", async () => {
    state.assignments = [
      {
        id: "assign_cancel_test",
        subject_id: "subj_01",
        instrument_id: "inst_cancel_test",
        instrument_name: "Daily Symptom Diary",
        status: "PENDING",
      },
    ];
    state.instruments = {
      inst_cancel_test: {
        id: "inst_cancel_test",
        name: "Daily Symptom Diary",
        description: "Record symptoms",
        items: {
          symptom_score: {
            label: "Symptom Score",
            type: "numeric",
            required: true,
            min: 0,
            max: 10,
          },
        },
      },
    };
    state.session.isDemoMode = true;
    state.activeQuestionnaire = {
      assignment: state.assignments[0],
      instrument: state.instruments.inst_cancel_test,
      answers: { symptom_score: 4 },
    };
    showView("view-questionnaire");
    await settle();

    const cancelBtn = document.getElementById("btn-cancel-questionnaire");
    expect(cancelBtn).not.toBeNull();
    cancelBtn.focus();
    cancelBtn.click();
    await settle();

    const dialog = document.getElementById("questionnaire-cancel-confirm");
    const keepBtn = document.getElementById("btn-cancel-keep-editing");
    const discardBtn = document.getElementById("btn-cancel-confirm-discard");
    expect(state.questionnaireCancelConfirmOpen).toBe(true);
    expect(dialog).not.toBeNull();
    expect(document.activeElement).toBe(keepBtn);

    // Shift+Tab wraps from Keep Editing to Discard Draft & Leave
    dialog.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Tab",
        shiftKey: true,
        bubbles: true,
        cancelable: true,
      })
    );
    expect(document.activeElement).toBe(discardBtn);

    // Forward Tab wraps back to Keep Editing
    dialog.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Tab",
        bubbles: true,
        cancelable: true,
      })
    );
    expect(document.activeElement).toBe(keepBtn);

    // Escape dismisses confirmation dialog without discarding active questionnaire and restores focus
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();

    expect(state.questionnaireCancelConfirmOpen).toBe(false);
    expect(state.activeQuestionnaire).not.toBeNull();
    expect(document.activeElement).toBe(cancelBtn);
    state.activeQuestionnaire = null;
  });

  it("drives participant portal tabs from a single state source across authenticated production mode, unauthenticated mode, and 6-tab demo mode", async () => {
    expect(tabs).toHaveLength(6);

    // 1. Authenticated non-demo mode renders only My Wallet and wraps keyboard navigation cleanly
    state.session.userId = "subject_001";
    state.session.token = "jwt_valid_subject_token"; // pragma: allowlist secret
    state.session.isOfflineMode = false;
    state.session.isDemoMode = false;
    showView("view-wallet");
    await settle();
    state.pinSetup.isOpen = false;
    await settle();
    expect(document.querySelectorAll('.nav-tabs [role="tab"]')).toHaveLength(1);

    // Gated views without rendered tabs must use role="region" + aria-label with zero dangling aria-labelledby
    for (const [viewId, expectedLabel] of [
      ["view-tasks", "My Daily Questionnaires"],
      ["view-compliance", "My Compliance Overview"],
      ["view-inbox", "My Notification Inbox"],
      ["view-consent", "My Informed Consent Review"],
      ["view-lay-summaries", "Plain-Language Clinical Trial Results"],
    ]) {
      const panel = document.getElementById(viewId);
      expect(panel.getAttribute("role")).toBe("region");
      expect(panel.getAttribute("aria-label")).toBe(expectedLabel);
      expect(panel.hasAttribute("aria-labelledby")).toBe(false);
    }

    for (const labelledEl of document.querySelectorAll("[aria-labelledby]")) {
      const refIds = labelledEl
        .getAttribute("aria-labelledby")
        .trim()
        .split(/\s+/);
      for (const refId of refIds) {
        expect(document.getElementById(refId)).not.toBeNull();
      }
    }

    const walletTab = document.getElementById("btn-tab-btn-wallet");
    expect(walletTab).not.toBeNull();
    expect(walletTab.getAttribute("aria-selected")).toBe("true");
    expect(walletTab.getAttribute("tabindex")).toBe("0");
    const walletPanelLive = document.getElementById("view-wallet");
    expect(walletPanelLive.getAttribute("role")).toBe("tabpanel");
    expect(walletPanelLive.getAttribute("aria-labelledby")).toBe(
      "btn-tab-btn-wallet"
    );
    walletTab.focus();
    walletTab.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "End",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(state.currentView).toBe("view-wallet");
    expect(document.activeElement).toBe(walletTab);

    // Unauthenticated non-demo mode hides all tabs and switches wallet to role="region" without dangling aria-labelledby
    state.session.token = null;
    await settle();
    expect(document.querySelectorAll('.nav-tabs [role="tab"]')).toHaveLength(0);
    const walletPanelGated = document.getElementById("view-wallet");
    expect(walletPanelGated.getAttribute("role")).toBe("region");
    expect(walletPanelGated.getAttribute("aria-label")).toBe(
      "Participant Financial Wallet"
    );
    expect(walletPanelGated.hasAttribute("aria-labelledby")).toBe(false);
    for (const labelledEl of document.querySelectorAll("[aria-labelledby]")) {
      const refIds = labelledEl
        .getAttribute("aria-labelledby")
        .trim()
        .split(/\s+/);
      for (const refId of refIds) {
        expect(document.getElementById(refId)).not.toBeNull();
      }
    }

    // 2. Demo mode renders all 6 tabs with bidirectional ARIA links and roving tabindex navigation
    state.session.token = null;
    state.session.userId = null;
    state.session.isDemoMode = true;
    await settle();

    const tabButtons = Array.from(
      document.querySelectorAll('.nav-tabs [role="tab"]')
    );
    expect(tabButtons).toHaveLength(6);

    // Check every tab <-> tabpanel bidirectional relationship and single-source selection
    for (const tab of tabs) {
      showView(tab.viewId);
      await settle();

      for (const candidate of tabs) {
        const btn = document.getElementById(candidate.buttonId);
        const panel = document.getElementById(candidate.viewId);
        expect(btn).not.toBeNull();
        expect(panel).not.toBeNull();
        expect(btn.getAttribute("aria-controls")).toBe(candidate.viewId);
        expect(panel.getAttribute("aria-labelledby")).toBe(candidate.buttonId);
        expect(panel.getAttribute("role")).toBe("tabpanel");

        const isSelected = candidate.id === tab.id;
        expect(btn.getAttribute("aria-selected")).toBe(String(isSelected));
        expect(btn.getAttribute("tabindex")).toBe(isSelected ? "0" : "-1");
        expect(panel.hasAttribute("hidden")).toBe(!isSelected);
        expect(panel.hasAttribute("inert")).toBe(!isSelected);
        if (!isSelected) {
          expect(getFocusableElements(panel)).toEqual([]);
        }
      }

      // Non-tab portal views (questionnaire, unavailable) must also remain hidden + inert
      for (const extraViewId of ["view-questionnaire", "view-unavailable"]) {
        const extraPanel = document.getElementById(extraViewId);
        expect(extraPanel.hasAttribute("hidden")).toBe(true);
        expect(extraPanel.hasAttribute("inert")).toBe(true);
        expect(getFocusableElements(extraPanel)).toEqual([]);
      }
    }

    // Verify ArrowLeft, ArrowRight, End, Home navigation across all 6 tabs
    showView("view-tasks");
    await settle();

    const firstTab = document.getElementById("btn-tab-btn-tasks");
    const lastTab = document.getElementById("btn-tab-btn-lay-summaries");
    firstTab.focus();

    // ArrowLeft from first wraps to 6th tab (Trial Results / Lay Summaries)
    firstTab.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "ArrowLeft",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(state.currentView).toBe("view-lay-summaries");
    expect(document.activeElement).toBe(lastTab);
    expect(lastTab.getAttribute("aria-selected")).toBe("true");

    // ArrowRight from 6th tab wraps back to 1st tab (Tasks)
    lastTab.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "ArrowRight",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(state.currentView).toBe("view-tasks");
    expect(document.activeElement).toBe(firstTab);

    // End jumps to 6th tab; Home jumps back to 1st tab
    firstTab.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "End",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(state.currentView).toBe("view-lay-summaries");
    expect(document.activeElement).toBe(lastTab);

    lastTab.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Home",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(state.currentView).toBe("view-tasks");
    expect(document.activeElement).toBe(firstTab);

    state.session.isDemoMode = false;
  });

  it("wires view-questionnaire as an accessible tabpanel with standalone fallback and flushes drafts immediately on tab exits", async () => {
    unmountApp();
    document.body.innerHTML = `<div id="app"></div>`;
    state.session.isDemoMode = true;
    state.session.isOfflineMode = true;
    state.session.userId = "subject_001";
    await initializeApp();
    await initSessionKey("tab-flush-secret", "subject_001");
    await clearAllSubmissions();
    await settle();

    await startQuestionnaire("assign_01");
    await settle();

    const tasksTab = document.getElementById("btn-tab-btn-tasks");
    const complianceTab = document.getElementById("btn-tab-btn-compliance");
    const questionnairePanel = document.getElementById("view-questionnaire");
    const tasksPanel = document.getElementById("view-tasks");

    expect(questionnairePanel.getAttribute("role")).toBe("tabpanel");
    expect(questionnairePanel.getAttribute("tabindex")).toBe("0");
    expect(questionnairePanel.getAttribute("aria-labelledby")).toBe(
      "btn-tab-btn-tasks"
    );
    expect(questionnairePanel.hasAttribute("hidden")).toBe(false);
    expect(questionnairePanel.hasAttribute("inert")).toBe(false);
    expect(tasksTab.getAttribute("aria-selected")).toBe("true");
    expect(tasksTab.getAttribute("aria-controls")).toBe("view-questionnaire");
    expect(tasksPanel.hasAttribute("hidden")).toBe(true);
    expect(tasksPanel.hasAttribute("inert")).toBe(true);

    // Untouched required VAS slider blocks validation with inline error and form banner
    document.getElementById("vssbp").value = "122";
    document.getElementById("vsdpb").value = "78";
    document.getElementById("vshr").value = "68";
    document.getElementById("has_symptoms_option_1").checked = true;
    document.getElementById("btn-submit-questionnaire").click();
    expect(state.signatureModalOpen).toBe(false);
    expect(
      document
        .getElementById("field-container-pain_scale")
        .classList.contains("has-error")
    ).toBe(true);
    expect(
      document.getElementById("questionnaire-form-error")?.textContent
    ).toContain("Please fix all form errors before signing.");

    // Deliberate 0 selection via pointerdown marks slider touched with Value: 0
    const painSlider = document.getElementById("pain_scale");
    painSlider.dispatchEvent(new Event("pointerdown", { bubbles: true }));
    expect(painSlider.getAttribute("data-touched")).toBe("true");
    expect(
      document.getElementById("pain_scale_display")?.textContent
    ).toContain("Value: 0");
    expect(validateActiveQuestionnaire()).toBe(true);

    // Switching tabs via TabBar flushes the encrypted draft immediately without waiting 1500ms
    complianceTab.click();
    await settle();

    expect(state.currentView).toBe("view-compliance");
    expect(state.activeQuestionnaire).toBeNull();
    expect(tasksTab.getAttribute("aria-controls")).toBe("view-tasks");

    const flushedDraft = await getDraft("assign_01");
    expect(flushedDraft).not.toBeNull();
    expect(flushedDraft.vssbp).toBe("122");
    expect(flushedDraft.pain_scale).toBe("0");

    tasksTab.click();
    await settle();
    expect(
      document.querySelector("#task-card-assign_01 .btn-start-task")
        ?.textContent
    ).toContain("Resume Survey");

    // Reopening restores touched VAS state; explicit discard does NOT re-save draft on leave
    await startQuestionnaire("assign_01");
    await settle();
    expect(
      document.getElementById("pain_scale")?.getAttribute("data-touched")
    ).toBe("true");
    expect(
      document.getElementById("pain_scale_display")?.textContent
    ).toContain("Value: 0");

    await confirmCancelQuestionnaire();
    await settle();
    expect(await getDraft("assign_01")).toBeNull();

    // Completing & signing submission also leaves view-questionnaire without re-saving a draft
    await startQuestionnaire("assign_01");
    await settle();
    document.getElementById("vssbp").value = "120";
    document.getElementById("vsdpb").value = "80";
    document.getElementById("vshr").value = "70";
    document.getElementById("has_symptoms_option_1").checked = true;
    const signedSlider = document.getElementById("pain_scale");
    signedSlider.dispatchEvent(
      new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true })
    );
    expect(validateActiveQuestionnaire()).toBe(true);
    document.getElementById("sign-username").value = "subject_001";
    document.getElementById("sign-password").value = "pass123";
    await verifyAndSubmitSignature();
    await settle();
    expect(await getDraft("assign_01")).toBeNull();

    // Standalone JSDOM fallback when #btn-tab-btn-tasks is absent
    unmountApp();
    document.body.innerHTML = `
      <section id="view-questionnaire" class="portal-view">
        <h2 id="questionnaire-title">Standalone Survey</h2>
      </section>
    `;
    showView("view-questionnaire");
    expect(
      document
        .getElementById("view-questionnaire")
        .getAttribute("aria-labelledby")
    ).toBe("questionnaire-title");

    clearSessionKey("subject_001");
    await clearAllSubmissions();
  });

  it("handles Escape inside #pin-reset-confirmation via cancelPINReset, restores SignOutConfirmModal cancel focus in PinSetupModal and PinUnlockModal, and renders semantic h2 titles across all 6 portal modals", async () => {
    const waitForSelector = async (selector, timeoutMs = 2000) => {
      const deadline = Date.now() + timeoutMs;
      while (Date.now() < deadline) {
        await nextTick();
        const found = document.querySelector(selector);
        if (found) return found;
        await new Promise((resolve) => setTimeout(resolve, 20));
      }
      await nextTick();
      return document.querySelector(selector);
    };

    const session = useSessionStore();
    const activeUserId = state.session.userId || "subject_001";
    state.session.userId = activeUserId;
    setActiveUserId(activeUserId);
    await initSessionKey("pin-focus-secret", activeUserId);
    await saveDraft("assign_01", { vssbp: "120" });
    state.draftPresence = { assign_01: true };

    // 1. PinSetupModal SignOutConfirmModal cancel restores focus to #btn-pin-setup-signout and renders h2
    session.pinSetup.isOpen = true;
    const setupModal = await waitForSelector("#portal-pin-setup-modal");
    expect(
      setupModal?.querySelector("h2#pin-setup-title")?.textContent
    ).toContain("Configure Security PIN");

    const setupSignOutBtn = document.getElementById("btn-pin-setup-signout");
    expect(setupSignOutBtn).not.toBeNull();
    setupSignOutBtn.click();

    const setupConfirmModal = await waitForSelector(
      "#pin-setup-signout-confirm-modal"
    );
    expect(setupConfirmModal).not.toBeNull();
    await settle();
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(
      document.getElementById("pin-setup-signout-confirm-modal")
    ).toBeNull();
    expect(session.pinSetup.isOpen).toBe(true);
    expect(document.activeElement).toBe(setupSignOutBtn);
    session.pinSetup.isOpen = false;
    await settle();

    // 2. PinUnlockModal: Escape blocked while locked, Escape inside #pin-reset-confirmation invokes cancelPINReset(), and SignOutConfirmModal cancel restores #btn-pin-unlock-signout / #btn-pin-reset-signout
    session.pinUnlock.isOpen = true;
    session.pinUnlock.confirmingReset = false;
    session.pinUnlock.isLockedOut = false;
    session.pinUnlock.failedAttempts = 0;
    const unlockModal = await waitForSelector("#portal-pin-unlock-modal");
    expect(
      unlockModal?.querySelector("h2#pin-unlock-title")?.textContent
    ).toContain("Device Locked - Enter Security PIN");

    // Escape outside reset confirmation keeps PinUnlockModal open
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(session.pinUnlock.isOpen).toBe(true);

    // SignOutConfirmModal from #btn-pin-unlock-signout restores focus on cancel
    const unlockSignOutBtn = document.getElementById("btn-pin-unlock-signout");
    unlockSignOutBtn.click();
    expect(
      await waitForSelector("#pin-unlock-signout-confirm-modal")
    ).not.toBeNull();
    await settle();
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(
      document.getElementById("pin-unlock-signout-confirm-modal")
    ).toBeNull();
    expect(document.activeElement).toBe(unlockSignOutBtn);

    // Enter #pin-reset-confirmation -> SignOutConfirmModal cancel restores #btn-pin-reset-signout -> Escape cancels PIN reset while keeping PinUnlockModal open
    requestPINReset();
    expect(await waitForSelector("#pin-reset-confirmation")).not.toBeNull();
    expect(session.pinUnlock.confirmingReset).toBe(true);

    const resetSignOutBtn = document.getElementById("btn-pin-reset-signout");
    resetSignOutBtn.click();
    expect(
      await waitForSelector("#pin-unlock-signout-confirm-modal-stay-btn")
    ).not.toBeNull();
    await settle();
    document
      .getElementById("pin-unlock-signout-confirm-modal-stay-btn")
      .click();
    await settle();
    expect(
      document.getElementById("pin-unlock-signout-confirm-modal")
    ).toBeNull();
    expect(document.activeElement).toBe(resetSignOutBtn);

    // Escape inside #pin-reset-confirmation invokes cancelPINReset()
    document.dispatchEvent(
      new KeyboardEvent("keydown", {
        key: "Escape",
        bubbles: true,
        cancelable: true,
      })
    );
    await settle();
    expect(session.pinUnlock.confirmingReset).toBe(false);
    expect(session.pinUnlock.isOpen).toBe(true);
    expect(document.getElementById("pin-reset-confirmation")).toBeNull();
    expect(document.activeElement).toBe(document.getElementById("unlock-pin"));

    session.pinUnlock.isOpen = false;
    await settle();

    // 3. Verify remaining 4 subject-portal modals (ReconsentModal, SignatureModal, QuestionnaireView cancel dialog, WalletDisburseModal) expose semantic <h2> titles
    state.pendingReconsent = {
      template_id: "tpl-h2",
      version_index: 2,
      title: "Consent v2",
      clauses: [],
      comprehension_questions: [],
    };
    openReconsentModal();
    expect(
      await waitForSelector(
        "#portal-reconsent-modal h2#portal-reconsent-modal-title"
      )
    ).not.toBeNull();
    state.reconsentModalOpen = false;
    state.pendingReconsent = null;
    await settle();

    openSignatureModal("consent");
    expect(
      await waitForSelector("#portal-sign-modal h2#portal-modal-title")
    ).not.toBeNull();
    closeSignatureModal();
    await settle();

    await startQuestionnaire("assign_01");
    await settle();
    state.questionnaireCancelConfirmOpen = true;
    expect(
      await waitForSelector(
        "#questionnaire-cancel-confirm h2#cancel-confirm-title"
      )
    ).not.toBeNull();
    state.questionnaireCancelConfirmOpen = false;
    state.activeQuestionnaire = null;
    await settle();

    showView("view-wallet");
    state.disburseModalOpen = true;
    expect(
      await waitForSelector("#wallet-disburse-modal h2#disburse-modal-title")
    ).not.toBeNull();
    state.disburseModalOpen = false;
    await settle();

    clearSessionKey("subject_001");
    await clearAllSubmissions();
  });
});
