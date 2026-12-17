// Bootstrap: restores the session, signs in, hydrates participant tasks & drafts,
// mounts the shell so initial route guards see authenticated state, renders views,
// and starts offline sync.
import { initHoverDetection } from "ui";

import { isAuthenticatedSession } from "../api/client.js";
import {
  MOCK_ASSIGNMENTS,
  MOCK_INSTRUMENTS,
  MOCK_NOTIFICATIONS,
} from "../data/mock-data.js";
import { logAuditRecord, renderLedger } from "../features/audit.js";
import {
  expirePortalSession,
  restoreSession,
  signIn,
  watchUserIdentity,
} from "../features/auth.js";
import { loadCompliance, renderCompliance } from "../features/compliance.js";
import { loadNotifications, renderInbox } from "../features/inbox.js";
import { showView } from "../features/navigation.js";
import { checkPINWrapper } from "../features/pin.js";
import { flushActiveQuestionnaireDraft } from "../features/questionnaire.js";
import {
  checkPendingReconsent,
  resolveReconsentStudyId,
} from "../features/reconsent.js";
import {
  hydrateSiteSupportContact,
  maskParticipantIdentifier,
} from "../features/site-support.js";
import { syncOfflineQueue } from "../features/sync.js";
import { resetSyncRetryInfo } from "../features/sync-status.js";
import {
  hydrateDraftPresence,
  loadAssignedInstruments,
  loadAssignedTasks,
  renderTasks,
} from "../features/tasks.js";
import {
  hasAttemptedWalletHydration,
  loadParticipantWallet,
  resetWalletHydrationAttempt,
} from "../features/wallet.js";
import {
  defaultPortalViewId,
  isScreenAvailable,
} from "../router/availability.js";
import {
  getPortalRouter,
  isPortalRouterMounted,
  resolveDefaultPortalRoute,
  syncActiveRouteEntities,
} from "../router/index.js";
import {
  PORTAL_IDLE_LOCK_MS,
  startPortalIdleLock,
} from "../infrastructure/session-security.js";
import { state } from "../stores/state.js";
import {
  clearInMemoryKey,
  getAssignmentsFromDB,
  getInstrumentsFromDB,
  getWrappedMasterKeyConfig,
} from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { bindPortalControls } from "./controls.js";
import { mountPortal } from "./mount.js";

let activeIdleLockController = null;

export function stopPortalIdleLock() {
  if (activeIdleLockController) {
    activeIdleLockController.stop();
    activeIdleLockController = null;
  }
}

export async function handlePortalIdleLock() {
  try {
    await flushActiveQuestionnaireDraft({ clearActive: false });
  } catch (err) {
    console.warn("Could not flush active draft before idle lock:", err);
  }
  clearInMemoryKey();
  const config = await getWrappedMasterKeyConfig().catch(() => ({
    wrappedKey: null,
  }));
  if (config?.wrappedKey) {
    await checkPINWrapper();
  } else {
    expirePortalSession({
      message:
        "Your session was locked after 15 minutes of inactivity. Sign in again to continue — your local survey drafts remain saved on this device.",
    });
  }
}

// Bootstrap Initialization
export async function initializeApp() {
  resetSyncRetryInfo();
  resetWalletHydrationAttempt();
  hydrateSiteSupportContact();
  await restoreSession();

  // Initialize and await MSW Mock Gateway Worker in explicit demo builds or opt-in MSW runs before network calls or mounting
  const shouldEnableMsw =
    import.meta.env.MODE === "demo" ||
    import.meta.env.VITE_DEMO_MODE === "true" ||
    import.meta.env.VITE_ENABLE_MSW === "true";

  if (
    typeof window !== "undefined" &&
    !window.__MOCK_TEST_ENV__ &&
    shouldEnableMsw
  ) {
    try {
      const { startMswWorker } = await import("../mocks/browser.js");
      await startMswWorker();
    } catch (err) {
      console.warn("[MSW] Failed to initialize worker:", err);
    }
  }

  // Hydrate OIDC / session credentials BEFORE mounting Vue & evaluating initial route guards
  await signIn();

  // Reconcile pre-mounted router if a caller mounted before initializeApp()
  if (isPortalRouterMounted()) {
    const existingRouter = getPortalRouter();
    await existingRouter.isReady();
    const activeRoute = existingRouter.currentRoute.value;
    if (activeRoute.name === "unavailable") {
      const requestedScreen = activeRoute.query?.screen
        ? String(activeRoute.query.screen)
        : "";
      if (requestedScreen && isScreenAvailable(requestedScreen)) {
        state.unavailableScreen = null;
        await existingRouter.replace({
          name: requestedScreen,
          query: { ...activeRoute.query, screen: undefined },
        });
      } else if (!requestedScreen) {
        const defaultRoute = resolveDefaultPortalRoute();
        if (defaultRoute.name !== "unavailable") {
          state.unavailableScreen = null;
          await existingRouter.replace(defaultRoute);
        }
      }
    } else if (activeRoute.name && !isScreenAvailable(activeRoute.name)) {
      if (activeRoute.path === "/" && activeRoute.name === "tasks") {
        state.unavailableScreen = null;
        await existingRouter.replace(resolveDefaultPortalRoute());
      } else {
        const blocked = String(activeRoute.name);
        state.unavailableScreen = blocked;
        await existingRouter.replace({
          name: "unavailable",
          query: { ...activeRoute.query, screen: blocked },
        });
      }
    }
  } else if (
    !isDemoModeActive() &&
    (isScreenAvailable("consent") || isScreenAvailable("wallet")) &&
    (state.currentView === "view-tasks" ||
      (state.currentView === "view-unavailable" &&
        (!state.unavailableScreen ||
          state.unavailableScreen === "tasks" ||
          state.unavailableScreen === "consent" ||
          state.unavailableScreen === "wallet")))
  ) {
    state.unavailableScreen = null;
    showView(defaultPortalViewId());
  }

  // Hydrate available screens' data BEFORE mountPortal so cold reloads see hydrated state
  // while sending zero requests to unmounted interop/econsent endpoints outside demo builds.
  let initialWalletHydration = null;
  if (isAuthenticatedSession()) {
    const userId = state.session.userId;
    if (isScreenAvailable("tasks")) {
      await loadAssignedTasks(userId);
    } else {
      state.assignments = [];
    }
    if (isScreenAvailable("tasks") || isScreenAvailable("questionnaire")) {
      await loadAssignedInstruments(userId);
    } else {
      state.instruments = {};
    }
    if (isScreenAvailable("compliance")) {
      await loadCompliance(userId);
    } else {
      state.compliance = null;
    }
    if (isScreenAvailable("inbox")) {
      await loadNotifications(userId);
    } else {
      state.notifications = [];
    }
    if (
      isScreenAvailable("wallet") &&
      !state.walletLoaded &&
      !state.walletLoading &&
      !hasAttemptedWalletHydration()
    ) {
      initialWalletHydration = loadParticipantWallet().catch((err) => {
        console.warn(
          "[Wallet] Initial wallet hydration warning:",
          err?.message
        );
      });
    }
  } else if (isDemoModeActive()) {
    // Explicit demo build: seed synthetic study data
    state.assignments = JSON.parse(JSON.stringify(MOCK_ASSIGNMENTS));
    state.notifications = JSON.parse(JSON.stringify(MOCK_NOTIFICATIONS));
    state.instruments = JSON.parse(JSON.stringify(MOCK_INSTRUMENTS));
  } else if (state.session.isOfflineMode && state.session.userId) {
    // Offline recovery for a previously authenticated participant: use cached IndexedDB records only
    const cachedAssignments = await getAssignmentsFromDB();
    const cachedInstruments = await getInstrumentsFromDB();
    state.assignments = Array.isArray(cachedAssignments)
      ? cachedAssignments
      : [];
    state.instruments = {};
    if (Array.isArray(cachedInstruments)) {
      cachedInstruments.forEach((inst) => {
        state.instruments[inst.id] = inst;
      });
    }
    state.notifications = [];
    state.compliance = null;
  } else {
    // Unauthenticated production session: zero synthetic tasks or overdue alerts
    state.assignments = [];
    state.notifications = [];
    state.instruments = {};
    state.compliance = null;
  }

  await hydrateDraftPresence(state.session.userId);

  // Mount Vue application & router AFTER session and task state are ready
  let portalRouter = null;
  if (typeof document !== "undefined") {
    const appEl = document.getElementById("app");
    if (appEl) {
      mountPortal(appEl);
      portalRouter = getPortalRouter();
      await portalRouter.isReady().catch(() => {});
    }

    // Dynamic Hover Pointer Capability Detection
    initHoverDetection();
  }

  // Set participant visual name (masked if email/PII)
  const nameEl = document.getElementById("session-subject-id");
  if (nameEl) {
    nameEl.textContent =
      maskParticipantIdentifier(state.session.userId) || "Not signed in";
  }

  // Initialize genesis compliance ledger
  await logAuditRecord(
    "GENESIS",
    {
      platform: import.meta.env.VITE_BRAND_NAME
        ? `${import.meta.env.VITE_BRAND_NAME} MyPortal`
        : "Cadence MyPortal",
      roles: state.session.roles,
    },
    "Patient companion portal session securely booted."
  );

  // Draw Initial Views now that DOM containers are mounted
  renderTasks();
  renderCompliance();
  renderInbox();
  renderLedger();

  // SyncNow, questionnaire, signature modal, eConsent and retry buttons
  bindPortalControls();

  // Restore active route entities (e.g. cold reload on /questionnaire?assignmentId=... or peek query params)
  if (portalRouter) {
    await syncActiveRouteEntities(portalRouter.currentRoute.value);
  }

  // Legacy /api/v1/econsent/reconsent/pending/* polling runs only in explicit demo mode;
  // authenticated participant sessions use /api/v1/participant/studies/{studyKey}/consent/* exclusively.
  if (isScreenAvailable("consent") && isDemoModeActive()) {
    if (!resolveReconsentStudyId() && initialWalletHydration) {
      await Promise.race([
        initialWalletHydration,
        new Promise((resolve) => setTimeout(resolve, 1500)),
      ]);
    }
    await checkPendingReconsent();
  }

  // Graceful Service Worker Registration (skipped when startMswWorker already registered unified sw.js?msw=1)
  if (
    typeof navigator !== "undefined" &&
    "serviceWorker" in navigator &&
    !window.__MOCK_TEST_ENV__ &&
    !shouldEnableMsw
  ) {
    const swBase = (import.meta.env.BASE_URL || "/subject-portal/").replace(
      /\/?$/,
      "/"
    );
    window.addEventListener("load", () => {
      navigator.serviceWorker
        .register(`${swBase}sw.js`, { scope: swBase })
        .then((reg) => {
          console.log("Service Worker registered with scope:", reg.scope);
        })
        .catch((err) => {
          console.error("Service Worker registration failed:", err);
        });
    });
  }

  // Switch database context and prompt PIN unlock/setup before running startup sync
  watchUserIdentity();
  await checkPINWrapper();

  // Start 15-minute wall-clock idle lock monitor (BEAC-NFR-702)
  stopPortalIdleLock();
  activeIdleLockController = startPortalIdleLock({
    timeoutMs: PORTAL_IDLE_LOCK_MS,
    isSessionActive: () =>
      Boolean(
        !isDemoModeActive() &&
        (isAuthenticatedSession() || state.session.userId) &&
        !state.pinUnlock.isOpen &&
        !state.pinSetup.isOpen
      ),
    onIdleLock: handlePortalIdleLock,
  });

  // Initial sync & sync queue rendering (stipend evaluation runs for authenticated or demo sessions)
  await syncOfflineQueue(false, {
    autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
  });

  // Attach online/offline listener
  if (typeof window !== "undefined") {
    window.addEventListener("online", () => {
      if (!isScreenAvailable("tasks")) {
        return;
      }
      console.log("[App] Network online detected. Triggering sync...");
      syncOfflineQueue(false, {
        autoDisburse: isAuthenticatedSession() || isDemoModeActive(),
      });
    });

    window.addEventListener("offline", async () => {
      console.log(
        "[App] Network offline detected. Enforcing PIN wrapper for offline operation..."
      );
      state.session.isOfflineMode = true;
      await checkPINWrapper();
    });
  }
}
