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
import { restoreSession, signIn, watchUserIdentity } from "../features/auth.js";
import { loadCompliance, renderCompliance } from "../features/compliance.js";
import { loadNotifications, renderInbox } from "../features/inbox.js";
import { showView } from "../features/navigation.js";
import { checkPINWrapper } from "../features/pin.js";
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
import { isScreenAvailable } from "../router/availability.js";
import {
  getPortalRouter,
  isPortalRouterMounted,
  resolveDefaultPortalRoute,
  syncActiveRouteEntities,
} from "../router/index.js";
import { state } from "../stores/state.js";
import { getAssignmentsFromDB, getInstrumentsFromDB } from "../sync-queue.js";
import { isDemoModeActive } from "../utils/demoMode.js";
import { bindPortalControls } from "./controls.js";
import { mountPortal } from "./mount.js";

// Bootstrap Initialization
export async function initializeApp() {
  resetSyncRetryInfo();
  resetWalletHydrationAttempt();
  hydrateSiteSupportContact();
  await restoreSession();

  // Initialize and await in-process Mock Gateway router in explicit demo builds or opt-in mock runs before network calls or mounting
  const shouldEnableMockGateway =
    import.meta.env.MODE === "demo" ||
    import.meta.env.VITE_DEMO_MODE === "true" ||
    import.meta.env.VITE_ENABLE_MSW === "true";
  const isPlaywrightNetworkMocked =
    typeof navigator !== "undefined" &&
    navigator.webdriver === true &&
    Boolean(import.meta.env.VITE_API_BASE_URL);

  if (
    typeof window !== "undefined" &&
    !window.__MOCK_TEST_ENV__ &&
    !isPlaywrightNetworkMocked &&
    shouldEnableMockGateway
  ) {
    try {
      const { startMswWorker } = await import("../mocks/browser.js");
      await startMswWorker();
    } catch (err) {
      console.warn("[MockGateway] Failed to initialize fetch router:", err);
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
    isScreenAvailable("wallet") &&
    (state.currentView === "view-tasks" ||
      (state.currentView === "view-unavailable" &&
        (!state.unavailableScreen ||
          state.unavailableScreen === "tasks" ||
          state.unavailableScreen === "wallet")))
  ) {
    state.unavailableScreen = null;
    showView("view-wallet");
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

  // Check for pending active re-consent only when the consent screen is available and signed in or in demo mode
  if (
    isScreenAvailable("consent") &&
    (isAuthenticatedSession() || isDemoModeActive())
  ) {
    if (!resolveReconsentStudyId() && initialWalletHydration) {
      await Promise.race([
        initialWalletHydration,
        new Promise((resolve) => setTimeout(resolve, 1500)),
      ]);
    }
    await checkPendingReconsent();
  }

  // Graceful Service Worker Registration for offline shell caching
  if (
    typeof navigator !== "undefined" &&
    "serviceWorker" in navigator &&
    typeof navigator.serviceWorker?.register === "function" &&
    !window.__MOCK_TEST_ENV__
  ) {
    const swBase = (import.meta.env.BASE_URL || "/subject-portal/").replace(
      /\/?$/,
      "/"
    );
    const registerPortalServiceWorker = () => {
      Promise.resolve(
        navigator.serviceWorker.register(`${swBase}sw.js`, { scope: swBase })
      )
        .then((reg) => {
          if (reg?.scope) {
            console.log("Service Worker registered with scope:", reg.scope);
          }
        })
        .catch((err) => {
          console.error("Service Worker registration failed:", err);
        });
    };
    if (typeof document !== "undefined" && document.readyState === "complete") {
      registerPortalServiceWorker();
    } else {
      window.addEventListener("load", registerPortalServiceWorker, {
        once: true,
      });
    }
  }

  // Switch database context and prompt PIN unlock/setup before running startup sync
  watchUserIdentity();
  await checkPINWrapper();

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
