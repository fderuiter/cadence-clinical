import {
  clearWebReturnUrl,
  notifySessionCacheCleared,
  notifySessionEnded,
  resetClinicalSession,
  runLogoutCleanups,
  webSessionCoordinator,
} from "../auth/sessionCoordinator.js";
import { purgeUserScopedStorage } from "../utils/userScopedStorage.js";

export function createEmptyAuthState(isDemoMode) {
  return {
    isAuthenticated: false,
    sessionExpired: false,
    isLoggingOut: false,
    /** @type {"initializing" | "challenge" | "unavailable" | "rechecking" | "ready"} */
    identityReadiness: "ready",
    /** @type {string | null} */
    identityReadinessDetail: null,
    /** @type {string | null} */
    crossTabSessionNotice: null,
    /** @type {string | null} */
    accessToken: null,
    /** @type {string | null} */
    idToken: null,
    /** @type {string | null} */
    gatewayRefreshToken: null,
    /** @type {string | null} */
    gatewayRefreshFamilyId: null,
    /** @type {number | null} */
    tokenExpiresAt: null,
    /** @type {any} */
    user: null,
    /** @type {string[]} */
    rawRoles: [],
    /** @type {string[]} */
    siteIds: [],
    /** @type {string[]} */
    studyIds: [],
    /** @type {string[]} */
    assignedStudies: [],
    /** @type {string[]} */
    assignedSites: [],
    hasAllStudiesScope: false,
    /** @type {string | null} */
    currentPersona: null,
    /** @type {string | null} */
    authError: null,
    /** @type {import("../api/kernel/entitlements").KernelEntitlements | null} */
    entitlements: null,
    entitlementsLoaded: false,
    /** @type {string | null} */
    subscriptionExpiredNotice: null,
    isDemoMode,
  };
}

export function preserveReadiness(s) {
  return {
    authError: s.authError,
    identityReadiness: s.identityReadiness,
    identityReadinessDetail: s.identityReadinessDetail,
    crossTabSessionNotice: s.crossTabSessionNotice,
  };
}

export function applyIdentityReadiness(s, nextState, detail = null) {
  if (
    !/^(?:initializing|challenge|unavailable|rechecking|ready)$/.test(nextState)
  ) {
    return;
  }
  s.identityReadiness = nextState;
  s.identityReadinessDetail = detail;
  if (nextState !== "ready") {
    s.isAuthenticated = false;
    s.accessToken = null;
    s.idToken = null;
    s.tokenExpiresAt = null;
  }
}

function applyUnavailableConvergence(s) {
  const notice = "Session verification unavailable in another tab.";
  s.authError = notice;
  s.identityReadiness = "unavailable";
  s.identityReadinessDetail = notice;
  s.crossTabSessionNotice = notice;
  if (s.isAuthenticated) s.expireSession();
}

export function applyRemoteSessionConvergence(
  s,
  event,
  loadIdentityActions,
  notifySessionEnded,
  purgeUserScopedStorage
) {
  const type = String(event?.type ?? "logout");
  if (type === "authority_unavailable") {
    applyUnavailableConvergence(s);
    return;
  }
  s.authError = null;
  s.identityReadiness = "challenge";
  s.identityReadinessDetail = null;
  s.crossTabSessionNotice = "Session ended in another tab. Sign in again.";
  if (!s.isAuthenticated && !s.accessToken) return;
  s.clearAuth();
  const reason = `cross-tab:${String(event?.reason ?? type)}`;
  void loadIdentityActions().then((m) =>
    m.performLocalSessionCleanup(s, reason, true, purgeUserScopedStorage)
  );
  notifySessionEnded({ reason });
}

function scrubLocalLogoutState(s, purgeLegacyAuthStorage) {
  clearWebReturnUrl();
  s.authError = null;
  s.identityReadiness = "challenge";
  s.identityReadinessDetail = null;
  s.crossTabSessionNotice = null;
  s.clearAuth();
  s.isLoggingOut = true;
  purgeLegacyAuthStorage();
  purgeUserScopedStorage(null);
  runLogoutCleanups();
  try {
    resetClinicalSession(s._p);
  } catch {
    // Pinia or store not ready
  }
  notifySessionCacheCleared({ reason: "logout" });
}

export async function runDemoLogout(
  s,
  purgeLegacyAuthStorage,
  runFullDemoReset
) {
  scrubLocalLogoutState(s, purgeLegacyAuthStorage);
  await runFullDemoReset(s._p);
  notifySessionEnded({ reason: "logout" });
}

export async function runProductionLogout(
  s,
  options,
  keycloak,
  purgeLegacyAuthStorage,
  loadIdentityActions
) {
  const priorAccessToken = s.accessToken;
  const priorFamilyId = s.gatewayRefreshFamilyId;
  const priorIdpRefreshToken = keycloak?.refreshToken || null;
  const wasDemoMode = s.isDemoMode;

  webSessionCoordinator.beginVoluntaryLogout();
  scrubLocalLogoutState(s, purgeLegacyAuthStorage);

  const remoteLogoutTask = loadIdentityActions()
    .then((m) =>
      m.completeRemoteLogoutAction(
        priorAccessToken,
        priorFamilyId,
        priorIdpRefreshToken,
        wasDemoMode,
        options
      )
    )
    .catch(() => {
      // Local scrub already completed fail-closed.
    });

  if (keycloak) {
    await Promise.all([
      Promise.resolve(keycloak.logout(options)),
      remoteLogoutTask,
    ]);
  } else {
    await remoteLogoutTask;
    notifySessionEnded({ reason: "logout" });
  }
}
