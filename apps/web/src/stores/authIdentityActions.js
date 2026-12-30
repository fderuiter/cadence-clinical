import { clearActiveStudyScope } from "./studyScopeBridge";
import {
  extractGatewayProblemCode,
  postGatewayAuthLogout,
  postGatewayAuthRefresh,
  postGatewayAuthRevoke,
  resolveCrossTabNoticeForReason,
  resolveReadinessForGatewayProblem,
} from "../auth/gatewayAuthClient.js";
import { getKeycloakClient } from "../auth/keycloak.js";
import {
  broadcastWorkspaceSessionEvent,
  invokeReadinessRechecker,
  notifySessionCacheCleared,
  notifySessionEnded,
  resetClinicalSession,
  runLogoutCleanups,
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

export function performLocalSessionCleanup(store, reason, purgeDrafts = false) {
  if (purgeDrafts) purgeUserScopedStorage(null);
  clearActiveStudyScope();
  runLogoutCleanups();
  try {
    resetClinicalSession(store._p);
  } catch {
    // Pinia or store not ready
  }
  notifySessionCacheCleared({ reason });
}

export async function executeGatewayLogout(
  priorAccessToken,
  priorFamilyId,
  priorIdpRefreshToken,
  options = {}
) {
  try {
    const logoutRes = await postGatewayAuthLogout({
      accessToken: priorAccessToken,
      familyId: priorFamilyId,
      idpRefreshToken: priorIdpRefreshToken,
      allSessions: options.allSessions !== false,
      reason: options.reason || "USER_LOGOUT",
    });
    if (!logoutRes.ok && priorFamilyId) {
      await postGatewayAuthRevoke({
        accessToken: priorAccessToken,
        familyId: priorFamilyId,
        reason: options.reason || "USER_LOGOUT",
      });
    }
  } catch {
    // Local scrub and cross-tab convergence already completed fail-closed.
  }
}

export async function recheckIdentityReadinessAction(store) {
  if (store.isDemoMode) {
    store.identityReadiness = "ready";
    store.identityReadinessDetail = null;
    return true;
  }
  store.identityReadiness = "rechecking";
  store.identityReadinessDetail = null;
  store.authError = null;
  return invokeReadinessRechecker();
}

export function convergeSessionFromRemoteAction(store, event = {}) {
  const type = String(event?.type || "logout");
  const reason = String(event?.reason || type);
  const notice = resolveCrossTabNoticeForReason(type, reason);
  const wasAuthenticated = store.isAuthenticated;

  if (type === "authority_unavailable") {
    store.authError = notice;
    store.identityReadiness = "unavailable";
    store.identityReadinessDetail = notice;
    store.crossTabSessionNotice = notice;
    if (wasAuthenticated) store.expireSession();
    return;
  }

  store.authError = null;
  store.identityReadiness = "challenge";
  store.identityReadinessDetail = null;
  store.crossTabSessionNotice = notice;
  if (wasAuthenticated || store.accessToken) {
    store.clearAuth();
    performLocalSessionCleanup(store, `cross-tab:${reason}`, true);
    notifySessionEnded({ reason: `cross-tab:${reason}` });
  }
}

export async function handlePrivilegedIdleTimeoutAction(store) {
  if (store.isDemoMode || !store.isAuthenticated) return;
  const keycloak = getKeycloakClient();
  const priorAccessToken = store.accessToken;
  const priorFamilyId = store.gatewayRefreshFamilyId;
  const priorIdpRefreshToken = keycloak?.refreshToken || null;
  const notice =
    "Your privileged session was cleared after 15 minutes of inactivity. Sign in again to continue.";

  store.authError = null;
  store.identityReadiness = "challenge";
  store.identityReadinessDetail = null;
  store.crossTabSessionNotice = notice;
  store.expireSession();
  performLocalSessionCleanup(store, "SESSION_INACTIVITY_TIMEOUT", false);
  broadcastWorkspaceSessionEvent("idle_timeout", "SESSION_INACTIVITY_TIMEOUT");
  notifySessionEnded({ reason: "SESSION_INACTIVITY_TIMEOUT" });

  if (priorAccessToken) {
    await executeGatewayLogout(
      priorAccessToken,
      priorFamilyId,
      priorIdpRefreshToken,
      { allSessions: false, reason: "SESSION_INACTIVITY_TIMEOUT" }
    );
  }
}

export function handleGatewaySessionProblemAction(store, _status, errorBody) {
  const code = extractGatewayProblemCode(errorBody);
  if (!code) return;
  const detail =
    typeof errorBody?.detail === "string" && errorBody.detail.trim()
      ? errorBody.detail.trim()
      : null;
  const { readiness, notice, eventType } = resolveReadinessForGatewayProblem(
    code,
    detail
  );
  store.authError = readiness === "unavailable" ? notice : null;
  store.identityReadiness = readiness;
  store.identityReadinessDetail = readiness !== "ready" ? notice : null;
  store.crossTabSessionNotice = notice;
  store.expireSession();
  performLocalSessionCleanup(store, code, false);
  broadcastWorkspaceSessionEvent(eventType, code);
  notifySessionEnded({ reason: code });
}

export async function logoutAction(store, options = {}, deps) {
  const {
    keycloak,
    beginVoluntaryLogout,
    clearWebReturnUrl,
    purgeLegacyAuthStorage,
    runFullDemoReset,
    isDemoBuild,
  } = deps;
  const priorAccessToken = store.accessToken;
  const priorFamilyId = store.gatewayRefreshFamilyId;
  const priorIdpRefreshToken = keycloak?.refreshToken || null;
  const wasDemoMode = store.isDemoMode;

  beginVoluntaryLogout();
  clearWebReturnUrl();
  store.authError = null;
  store.identityReadiness = "challenge";
  store.identityReadinessDetail = null;
  store.crossTabSessionNotice = null;
  store.clearAuth();
  store.isLoggingOut = true;
  purgeLegacyAuthStorage();
  performLocalSessionCleanup(store, "logout", true);
  broadcastWorkspaceSessionEvent("logout", options.reason || "USER_LOGOUT");

  const gatewayLogoutTask =
    !wasDemoMode && priorAccessToken
      ? executeGatewayLogout(
          priorAccessToken,
          priorFamilyId,
          priorIdpRefreshToken,
          options
        )
      : Promise.resolve();

  if (isDemoBuild()) await runFullDemoReset(store._p);
  if (keycloak) {
    await Promise.all([
      Promise.resolve(keycloak.logout(options)),
      gatewayLogoutTask,
    ]);
  } else {
    await gatewayLogoutTask;
    notifySessionEnded({ reason: "logout" });
  }
}

export async function rotateGatewayRefreshFamilyAction(store) {
  if (!store.gatewayRefreshToken) return null;
  const keycloak = getKeycloakClient();
  const res = await postGatewayAuthRefresh({
    refreshToken: store.gatewayRefreshToken,
    idpRefreshToken: keycloak?.refreshToken || null,
  });
  if (!res.ok || !res.data?.refresh_token) {
    store.gatewayRefreshToken = null;
    return null;
  }
  store.gatewayRefreshToken = res.data.refresh_token;
  store.gatewayRefreshFamilyId =
    res.data.family_id || store.gatewayRefreshFamilyId;
  if (res.data.access_token) store.accessToken = res.data.access_token;
  if (res.data.access_token_expires_at) {
    const parsed = Date.parse(res.data.access_token_expires_at);
    if (!Number.isNaN(parsed)) store.tokenExpiresAt = parsed;
  }
  return store.accessToken;
}
