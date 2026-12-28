// Participant identity: cached user, PIN-gated session state, Keycloak sign-in, logout.
import {
  DEFAULT_DEMO_PARTICIPANT,
  DEFAULT_DEMO_SITE,
  DEMO_SPONSOR,
  DEMO_STUDY,
} from "demo-fixtures";
import {
  createOidcSessionCoordinator,
  resolveOidcRedirectUri,
} from "ui/session";
import {
  extractPrimarySiteId,
  extractPrimaryStudyId,
  extractTenantId,
  isCanonicalGuid,
} from "ui/scope";
import { watch } from "vue";

import {
  isIdleLockHeld,
  runLogoutHooks,
  setIdleLockHeld,
} from "../infrastructure/session-security.js";
import { defaultPortalViewId } from "../router/availability.js";
import { resetAllParticipantStores, state } from "../stores/state.js";
import {
  clearInMemoryKey,
  clearSessionKeyFromDB,
  closeDatabase,
  destroyParticipantDatabase,
  getActiveUserId,
  getAllSubmissions,
  getDraftAssignmentIds,
  getInMemorySessionKey,
  getWrappedMasterKeyConfig,
  hasTrackedLocalQueueActivity,
  initSessionKey,
  setActiveUserId,
  setTrackedLocalQueueActivity,
} from "../sync-queue.js";
import { isDemoBuild, isDemoModeActive } from "../utils/demoMode.js";
import { clearToasts, showToast } from "../widgets/toast.js";
import {
  clearMockStorageAuthKeys,
  hasInjectedMockStorageAuth,
  readMockStorageCredentials,
  readStoredScopeIds,
} from "./auth-storage.js";
import { renderCompliance } from "./compliance.js";
import { clearHandDrawnViews } from "./hand-drawn-views.js";
import { renderInbox } from "./inbox.js";
import { checkPINWrapper, clearPendingResetMasterKey } from "./pin.js";
import { NEW_PIN_TRIES_REQUEST_KEY, resetPinUnlockState } from "./pin-vault.js";
import {
  flushActiveQuestionnaireDraft,
  hasUnsavedQuestionnaireDrafts,
} from "./questionnaire.js";
import { showView } from "./navigation.js";
import {
  checkOnline,
  renderSyncQueueList,
  resetSyncRetryInfo,
} from "./sync-status.js";
import { renderTasks } from "./tasks.js";

let lastInspectedSignOutState = {
  draftCount: 0,
  unsyncedCount: 0,
};

export function isUnsyncedOrLockedSubmission(sub) {
  if (!sub || sub.unrecoverable) {
    return false;
  }
  return (
    sub.status === "QUEUED" ||
    sub.status === "DECRYPTION_ERROR" ||
    Boolean(sub.locked)
  );
}

export async function prepareSignOutGuardState() {
  lastInspectedSignOutState = { draftCount: 0, unsyncedCount: 0 };
  try {
    await flushActiveQuestionnaireDraft();
  } catch (err) {
    console.warn("Could not flush active draft before sign-out check:", err);
  }
  const [draftIdsResult, allSubsResult] = await Promise.all([
    getDraftAssignmentIds(state.session.userId).catch(() => null),
    getAllSubmissions().catch(() => null),
  ]);
  lastInspectedSignOutState.draftCount = Array.isArray(draftIdsResult)
    ? draftIdsResult.length
    : 0;
  if (Array.isArray(allSubsResult)) {
    state.submissions = allSubsResult;
    lastInspectedSignOutState.unsyncedCount = allSubsResult.filter(
      isUnsyncedOrLockedSubmission
    ).length;
  } else {
    lastInspectedSignOutState.unsyncedCount = 0;
  }
  const hasPersistedPending =
    lastInspectedSignOutState.draftCount > 0 ||
    lastInspectedSignOutState.unsyncedCount > 0;
  setTrackedLocalQueueActivity(hasPersistedPending);
  if (lastInspectedSignOutState.draftCount === 0) {
    state.draftPresence = {};
  }
  if (!hasUnsavedQuestionnaireDrafts() && Array.isArray(state.assignments)) {
    if (lastInspectedSignOutState.draftCount === 0) {
      state.assignments.forEach((a) => {
        if (a && a.has_draft) a.has_draft = false;
      });
    }
    if (lastInspectedSignOutState.unsyncedCount === 0) {
      state.assignments.forEach((a) => {
        if (a && a.status === "PENDING_SYNC") a.status = "PENDING";
      });
    }
  }
}

export function hasUnsavedOrUnsyncedLocalData() {
  if (hasUnsavedQuestionnaireDrafts()) {
    return true;
  }
  if (hasTrackedLocalQueueActivity()) {
    return true;
  }
  if (
    lastInspectedSignOutState.draftCount > 0 ||
    lastInspectedSignOutState.unsyncedCount > 0
  ) {
    return true;
  }
  if (
    Array.isArray(state.assignments) &&
    state.assignments.some(
      (a) => Boolean(a?.has_draft) || a?.status === "PENDING_SYNC"
    )
  ) {
    return true;
  }
  if (
    Array.isArray(state.submissions) &&
    state.submissions.some(isUnsyncedOrLockedSubmission)
  ) {
    return true;
  }
  return false;
}

function transitionParticipantScope(nextUserId) {
  const normalizedNext = nextUserId || null;
  const prevUserId = getActiveUserId();
  if (prevUserId !== normalizedNext) {
    clearPendingResetMasterKey();
    clearInMemoryKey();
    resetPinUnlockState();
    state.submissions = [];
    void renderSyncQueueList([]);
  }
  setActiveUserId(normalizedNext);
}

// A fresh sign-in is the only thing that ends an idle lock.
function endIdleLock() {
  setIdleLockHeld(getAuthStoragePort().local, false);
  state.idleLock.isOpen = false;
  state.idleLock.lostUnsavedAnswers = false;
}

async function ensureEphemeralDemoSessionKey() {
  if (!state.session.token && isDemoModeActive() && !getInMemorySessionKey()) {
    const config = await getWrappedMasterKeyConfig();
    if (!config.wrappedKey) {
      const demoMaterial = state.session.userId || "demo-material";
      try {
        await initSessionKey(demoMaterial, state.session.userId);
      } catch (err) {
        console.warn("Failed to initialize ephemeral demo session key:", err);
      }
    }
  }
}

function getPortalCurrentReturnUrl() {
  if (typeof window === "undefined" || !window.location) {
    return null;
  }
  const { pathname, search, hash } = window.location;
  const path = pathname || import.meta.env?.BASE_URL || "/subject-portal/";
  // Signing in opens the screens, so come back to the start, not to the notice.
  return `${path.replace(/\/unavailable$/, "/")}${search || ""}${hash || ""}`;
}

function applyRestoredReturnUrl(savedReturnUrl) {
  if (
    !savedReturnUrl ||
    typeof window === "undefined" ||
    !window.history?.replaceState
  ) {
    return;
  }
  const currentUrl = getPortalCurrentReturnUrl();
  if (savedReturnUrl !== currentUrl) {
    try {
      window.history.replaceState(null, "", savedReturnUrl);
    } catch {
      // Ignore history errors in restricted test environments.
    }
  }
  const hashIdx = savedReturnUrl.indexOf("#");
  if (hashIdx >= 0) {
    const hashTarget = savedReturnUrl.slice(hashIdx + 1).replace(/^\/+/, "");
    if (hashTarget.startsWith("view-")) {
      showView(hashTarget);
    }
  }
}

function readScopeFromCurrentUrl() {
  if (typeof window === "undefined" || !window.location) {
    return { studyId: null, siteId: null };
  }
  const searchParams = new URLSearchParams(window.location.search || "");
  let studyId = searchParams.get("studyId")?.trim() || null;
  let siteId = searchParams.get("siteId")?.trim() || null;

  if ((!studyId || !siteId) && window.location.hash?.includes("?")) {
    const hashQuery = window.location.hash.slice(
      window.location.hash.indexOf("?") + 1
    );
    const hashParams = new URLSearchParams(hashQuery);
    studyId = studyId || hashParams.get("studyId")?.trim() || null;
    siteId = siteId || hashParams.get("siteId")?.trim() || null;
  }

  return { studyId, siteId };
}

function getAuthStoragePort() {
  return {
    session: typeof sessionStorage !== "undefined" ? sessionStorage : null,
    local: typeof localStorage !== "undefined" ? localStorage : null,
  };
}

export function hydrateSessionScopeFromClaims(
  claimsSource = null,
  fallbackToken = null
) {
  const claimTenantId =
    extractTenantId(claimsSource) || extractTenantId(fallbackToken);
  const claimStudyId =
    extractPrimaryStudyId(claimsSource) || extractPrimaryStudyId(fallbackToken);
  const claimSiteId =
    extractPrimarySiteId(claimsSource) || extractPrimarySiteId(fallbackToken);
  const urlScope = readScopeFromCurrentUrl();
  const { storedTenantId, storedStudyId, storedSiteId } =
    readStoredScopeIds(getAuthStoragePort());

  const nextTenantId =
    (isCanonicalGuid(claimTenantId) ? claimTenantId : null) ||
    (isCanonicalGuid(storedTenantId) ? storedTenantId.trim() : null) ||
    (isCanonicalGuid(state.session.tenantId)
      ? state.session.tenantId.trim()
      : null) ||
    null;
  const nextStudyId =
    claimStudyId ||
    urlScope.studyId ||
    storedStudyId ||
    state.session.studyId ||
    null;
  const nextSiteId =
    claimSiteId ||
    urlScope.siteId ||
    storedSiteId ||
    state.session.siteId ||
    null;

  state.session.tenantId = nextTenantId;
  state.session.studyId = nextStudyId;
  state.session.siteId = nextSiteId;

  try {
    if (typeof localStorage !== "undefined") {
      if (isCanonicalGuid(claimTenantId)) {
        localStorage.setItem("oidc_tenant_id", claimTenantId);
      }
      if (claimStudyId) {
        localStorage.setItem("oidc_study_id", claimStudyId);
      }
      if (claimSiteId) {
        localStorage.setItem("oidc_site_id", claimSiteId);
      }
    }
  } catch {
    // Ignore storage write errors in restricted environments.
  }

  return nextTenantId
    ? { tenantId: nextTenantId, studyId: nextStudyId, siteId: nextSiteId }
    : { studyId: nextStudyId, siteId: nextSiteId };
}

export const portalSessionCoordinator = createOidcSessionCoordinator({
  minValiditySeconds: 30,
  getKeycloak: () =>
    typeof window !== "undefined" ? window.keycloakInstance || null : null,
  getCurrentReturnUrl: getPortalCurrentReturnUrl,
  onTokenRefreshed: (nextToken, kc) => {
    if (nextToken) {
      state.session.token = nextToken;
      state.session.sessionExpired = false;
      state.authError = "";
      hydrateSessionScopeFromClaims(kc?.tokenParsed || null, nextToken);
    }
  },
  onSessionExpired: ({ returnUrl }) => {
    expirePortalSession({ returnUrl, fromCoordinator: true });
  },
});

/**
 * Transitions the portal out of Authenticated when token refresh or HTTP 401
 * recovery fails, clearing the stale bearer token while preserving active
 * questionnaires and encrypted IndexedDB drafts.
 */
export function expirePortalSession({
  message,
  returnUrl,
  fromCoordinator = false,
} = {}) {
  state.session.token = null;
  state.session.isDemoMode = false;
  state.session.sessionExpired = true;
  state.authError =
    message ||
    "Your session has expired. Sign in again to continue — your local survey drafts remain saved on this device.";

  if (!fromCoordinator) {
    portalSessionCoordinator.markSessionExpired({
      reason: "expired",
      returnUrl,
    });
  }
}

export async function ensurePortalSessionToken(minValidity = 30) {
  if (typeof window !== "undefined" && window.keycloakInstance) {
    if (
      portalSessionCoordinator.resolveKeycloak() !== window.keycloakInstance
    ) {
      portalSessionCoordinator.attachKeycloak(window.keycloakInstance);
    }
    return await portalSessionCoordinator.ensureFreshToken(minValidity);
  }
  return {
    ok: Boolean(state.session.token),
    refreshed: false,
    token: state.session.token || null,
  };
}

export async function refreshPortalSessionOnUnauthorized({ returnUrl } = {}) {
  if (typeof window !== "undefined" && window.keycloakInstance) {
    if (
      portalSessionCoordinator.resolveKeycloak() !== window.keycloakInstance
    ) {
      portalSessionCoordinator.attachKeycloak(window.keycloakInstance);
    }
    const result = await portalSessionCoordinator.refreshOnUnauthorized({
      returnUrl,
    });
    if (result.ok && result.token) {
      state.session.token = result.token;
      state.session.sessionExpired = false;
      state.authError = "";
      return result;
    }
    if (!state.session.sessionExpired) {
      expirePortalSession({ returnUrl, fromCoordinator: true });
    }
    return result;
  }

  expirePortalSession({ returnUrl });
  return { ok: false, refreshed: false, token: null };
}

// Restores the cached user identity without persisting or pre-populating unwrapped keys in production.
export async function restoreSession() {
  let cachedUserId = null;
  try {
    cachedUserId = localStorage.getItem("oidc_user_id");
  } catch (err) {
    console.warn("Failed to read oidc_user_id from localStorage:", err);
  }

  if (cachedUserId) {
    state.session.userId = cachedUserId;
  }
  hydrateSessionScopeFromClaims();
  transitionParticipantScope(state.session.userId);
  await clearSessionKeyFromDB(state.session.userId);

  if (!hasInjectedMockStorageAuth(getAuthStoragePort())) {
    await ensureEphemeralDemoSessionKey();
  }
}

async function createKeycloakClient() {
  const KeycloakClass =
    window.Keycloak || (await import("keycloak-js")).default;
  if (!KeycloakClass) return null;
  const defaultKeycloakUrl = import.meta.env.PROD
    ? ""
    : "http://localhost:8080/";
  const keycloak = new KeycloakClass({
    url: import.meta.env.VITE_KEYCLOAK_URL || defaultKeycloakUrl,
    realm: import.meta.env.VITE_KEYCLOAK_REALM || "cadence",
    clientId: import.meta.env.VITE_KEYCLOAK_CLIENT_ID || "cadence-participant",
  });
  window.keycloakInstance = keycloak;
  portalSessionCoordinator.attachKeycloak(keycloak);
  return keycloak;
}

async function applySignInToPinCount(keycloak, userId) {
  try {
    const { noteOnlineSignIn } = await import("./pin-new-tries.js");
    await noteOnlineSignIn(keycloak, userId, getAuthStoragePort().session);
  } catch (err) {
    // A paused PIN stays paused.
    console.warn("Could not apply the sign-in to the PIN count:", err);
  }
}

// Signs in through injected storage credentials (non-prod/demo only) or Keycloak (check-sso).
// Outside explicit demo builds, never silently falls back to demo mode or a synthetic user ID.
export async function signIn() {
  state.authError = "";

  if (typeof window !== "undefined" && !window.__MOCK_TEST_ENV__) {
    const idleLocked =
      !isDemoBuild() && isIdleLockHeld(getAuthStoragePort().local);
    const { userId: storageUser, token: storageToken } =
      readMockStorageCredentials(getAuthStoragePort(), { warnOnError: true });
    if (storageUser && storageToken && !idleLocked) {
      if (state.session.userId !== storageUser) {
        clearInMemoryKey();
      }
      state.session.userId = storageUser;
      state.session.token = storageToken;
      state.session.isOfflineMode = false;
      state.session.isDemoMode = false;
      state.session.sessionExpired = false;
      hydrateSessionScopeFromClaims(null, storageToken);
      portalSessionCoordinator.markAuthenticated(storageToken);
      transitionParticipantScope(storageUser);
      await ensureEphemeralDemoSessionKey();
      applyRestoredReturnUrl(portalSessionCoordinator.consumeReturnUrl());
      return;
    }

    if (isDemoBuild()) {
      const demoSubjectCode = DEFAULT_DEMO_PARTICIPANT?.subjectCode || null;
      state.session.userId = state.session.userId || demoSubjectCode;
      state.session.studyId = state.session.studyId || DEMO_STUDY?.code || null;
      state.session.siteId =
        state.session.siteId || DEFAULT_DEMO_SITE?.code || null;
      state.session.sponsorCode =
        state.session.sponsorCode || DEMO_SPONSOR?.code || null;
      state.session.token = null;
      state.session.isOfflineMode = true;
      state.session.isDemoMode = true;
      state.session.sessionExpired = false;
      transitionParticipantScope(state.session.userId);
      await ensureEphemeralDemoSessionKey();
      return;
    } else {
      try {
        const keycloak = await createKeycloakClient();
        if (keycloak) {
          keycloak.onAuthLogout = () => {
            if (!portalSessionCoordinator.isSessionExpired()) {
              expirePortalSession();
            }
          };

          const portalBase = (
            import.meta.env?.BASE_URL || "/subject-portal/"
          ).replace(/\/?$/, "/");
          await keycloak.init({
            // While locked, accept only the return leg of a sign-in that the
            // participant just completed, never a remembered session.
            ...(idleLocked ? {} : { onLoad: "check-sso" }),
            pkceMethod: "S256",
            silentCheckSsoRedirectUri: `${window.location.origin}${portalBase}silent-check-sso.html`,
            silentCheckSsoFallback: false,
            messageReceiveTimeout: 1500,
          });

          if (keycloak.authenticated && keycloak.token) {
            const authenticatedUserId =
              keycloak.subject ||
              keycloak.tokenParsed?.preferred_username ||
              null;
            state.session.userId = authenticatedUserId;
            state.session.token = keycloak.token;
            state.session.isOfflineMode = false;
            state.session.isDemoMode = false;
            state.session.sessionExpired = false;
            endIdleLock();
            hydrateSessionScopeFromClaims(
              keycloak.tokenParsed || null,
              keycloak.token
            );
            portalSessionCoordinator.markAuthenticated(keycloak.token);
            transitionParticipantScope(authenticatedUserId);
            await applySignInToPinCount(keycloak, authenticatedUserId);

            if (authenticatedUserId) {
              try {
                localStorage.setItem("oidc_user_id", authenticatedUserId);
              } catch (err) {
                console.warn(
                  "Failed to save oidc_user_id to localStorage:",
                  err
                );
              }
            }
            applyRestoredReturnUrl(portalSessionCoordinator.consumeReturnUrl());
            return;
          }
        }
      } catch (err) {
        console.warn("Keycloak check-sso failed or unreachable:", err.message);
        window.keycloakInstance = null;
        portalSessionCoordinator.attachKeycloak(null);
      }

      // Unauthenticated in a non-demo build: preserve cached offline identity only when offline with a PIN wrapper.
      state.session.isDemoMode = false;
      state.session.token = null;
      if (!idleLocked && !checkOnline() && state.session.userId) {
        transitionParticipantScope(state.session.userId);
        const config = await getWrappedMasterKeyConfig();
        if (config.wrappedKey) {
          state.session.isOfflineMode = true;
          return;
        }
      }

      state.session.userId = null;
      state.session.isOfflineMode = false;
      transitionParticipantScope(null);
      state.idleLock.isOpen = idleLocked;
    }
  } else {
    // Under Vitest (__MOCK_TEST_ENV__), preserve explicit test configuration without forcing demo mode.
    if (!state.session.token && !isDemoModeActive()) {
      let cachedUserId;
      try {
        cachedUserId = localStorage.getItem("oidc_user_id");
      } catch {
        cachedUserId = null;
      }
      const defaultDemoId = DEFAULT_DEMO_PARTICIPANT?.subjectCode || null;
      if (
        !cachedUserId &&
        (state.session.userId === "subject_001" ||
          (defaultDemoId && state.session.userId === defaultDemoId))
      ) {
        state.session.userId = null;
      }
      state.session.isOfflineMode = false;
    } else if (state.session.token) {
      state.session.isOfflineMode = false;
    }
    transitionParticipantScope(state.session.userId);
  }
}

// Initiates interactive OIDC sign-in when an unauthenticated participant clicks Sign In.
export async function login(options = {}) {
  state.authError = "";
  const candidateReturnUrl =
    options?.returnUrl ||
    portalSessionCoordinator.peekReturnUrl() ||
    getPortalCurrentReturnUrl();
  const savedReturnUrl =
    portalSessionCoordinator.saveReturnUrl(candidateReturnUrl) ||
    portalSessionCoordinator.peekReturnUrl();

  try {
    const { userId: storageUser, token: storageToken } =
      readMockStorageCredentials(getAuthStoragePort());
    if (storageToken && (storageUser || state.session.userId)) {
      const resolvedUser = storageUser || state.session.userId;
      state.session.userId = resolvedUser;
      state.session.token = storageToken;
      state.session.isOfflineMode = false;
      state.session.isDemoMode = false;
      state.session.sessionExpired = false;
      endIdleLock();
      hydrateSessionScopeFromClaims(null, storageToken);
      portalSessionCoordinator.markAuthenticated(storageToken);
      transitionParticipantScope(resolvedUser);
      await ensureEphemeralDemoSessionKey();
      applyRestoredReturnUrl(portalSessionCoordinator.consumeReturnUrl());
      return;
    }

    if (isDemoBuild()) {
      const demoUserId =
        state.session.userId || DEFAULT_DEMO_PARTICIPANT?.subjectCode || null;
      state.session.userId = demoUserId;
      state.session.studyId = state.session.studyId || DEMO_STUDY?.code || null;
      state.session.siteId =
        state.session.siteId || DEFAULT_DEMO_SITE?.code || null;
      state.session.sponsorCode =
        state.session.sponsorCode || DEMO_SPONSOR?.code || null;
      state.session.token = null;
      state.session.isOfflineMode = true;
      state.session.isDemoMode = true;
      state.session.sessionExpired = false;
      transitionParticipantScope(demoUserId);
      await ensureEphemeralDemoSessionKey();
      return;
    } else {
      let keycloak =
        typeof window !== "undefined" ? window.keycloakInstance : null;
      if (!keycloak && typeof window !== "undefined") {
        keycloak = await createKeycloakClient();
        if (keycloak) {
          await keycloak.init({ pkceMethod: "S256" });
        }
      } else if (
        keycloak &&
        portalSessionCoordinator.resolveKeycloak() !== keycloak
      ) {
        portalSessionCoordinator.attachKeycloak(keycloak);
      }

      if (keycloak && typeof keycloak.login === "function") {
        const redirectUri =
          options?.redirectUri ||
          resolveOidcRedirectUri(savedReturnUrl, {
            basePath: import.meta.env?.BASE_URL || "/subject-portal/",
          });
        await keycloak.login({
          redirectUri,
          // Ask for the password again instead of reusing the remembered session.
          ...(state.idleLock.isOpen ||
          state.pinUnlock.isLockedOut ||
          isIdleLockHeld(getAuthStoragePort().local)
            ? { prompt: "login" }
            : {}),
        });
        return;
      }

      state.authError =
        "Identity provider is currently unavailable. Please check your connection and try signing in again.";
    }
  } catch (err) {
    state.authError = `Unable to start sign-in: ${err.message || err}`;
  }
}

let identityWatcherInstalled = false;

// Switches per-user database context and triggers PIN unlock/setup when the active user identifier changes.
export function watchUserIdentity() {
  if (identityWatcherInstalled) return;
  identityWatcherInstalled = true;

  watch(
    () => state.session.userId,
    async (newUid, oldUid) => {
      if (newUid !== oldUid) {
        clearPendingResetMasterKey();
        clearInMemoryKey();
        resetPinUnlockState();
        state.submissions = [];
        void renderSyncQueueList([]);
        setActiveUserId(newUid);
        if (isDemoModeActive()) {
          const config = await getWrappedMasterKeyConfig();
          if (!config.wrappedKey && newUid) {
            try {
              await initSessionKey(newUid, newUid);
            } catch (err) {
              console.warn(
                "Failed to derive ephemeral demo key on identity change:",
                err
              );
            }
          }
        } else if (newUid) {
          await checkPINWrapper();
        }
      }
    }
  );
}

function clearPortalStorageOnLogout() {
  try {
    for (const k of [
      "oidc_user_id",
      "oidc_study_id",
      "oidc_site_id",
      "oidc_tenant_id",
    ]) {
      localStorage.removeItem(k);
    }
    sessionStorage.removeItem("oidc_pending_pin_reset");
    sessionStorage.removeItem(NEW_PIN_TRIES_REQUEST_KEY);
    clearMockStorageAuthKeys(getAuthStoragePort());
  } catch (err) {
    console.warn("Failed to clear session storage keys on logout:", err);
  }
}

// Empties the stores and the page.
function clearParticipantWorkspace({ signedOut }) {
  resetSyncRetryInfo();
  clearPendingResetMasterKey();
  clearInMemoryKey();
  resetAllParticipantStores();
  clearHandDrawnViews();
  void renderSyncQueueList([]);
  setActiveUserId(null);
  renderTasks();
  renderCompliance();
  renderInbox();
  runLogoutHooks({ signedOut });
}

/**
 * Idle lock for a session that has no Security PIN to lock behind: removes
 * everything the participant could see and asks for a fresh sign-in. The
 * participant's own database on this device is left alone.
 */
export function lockIdleSession({ lostUnsavedAnswers = false } = {}) {
  setIdleLockHeld(getAuthStoragePort().local, true);
  clearParticipantWorkspace({ signedOut: false });
  clearToasts();
  showView(defaultPortalViewId());
  expirePortalSession({
    message:
      "Your session was locked after 15 minutes of inactivity. Sign in again to continue.",
  });
  state.idleLock.lostUnsavedAnswers = lostUnsavedAnswers;
  state.idleLock.isOpen = true;
}

// User logout clears cached OIDC identity, active in-memory PIN key, and session state.
export async function logout(options = {}) {
  const confirmed = Boolean(options?.confirmed || options?.force);
  if (!confirmed && hasUnsavedOrUnsyncedLocalData()) {
    if (!state.activeQuestionnaire) {
      await prepareSignOutGuardState();
    }
    if (hasUnsavedOrUnsyncedLocalData()) {
      state.signOutGuardOpen = true;
      showToast(
        "You have unsaved survey drafts or unsent submissions on this device. Please confirm sign-out to continue.",
        { variant: "error" }
      );
      return { signedOut: false, guarded: true };
    }
  }

  lastInspectedSignOutState = { draftCount: 0, unsyncedCount: 0 };
  setTrackedLocalQueueActivity(false);
  state.signOutGuardOpen = false;
  portalSessionCoordinator.beginVoluntaryLogout();
  const wasDemo = Boolean(state.session.isDemoMode);
  const prevView = state.currentView;
  const prevUserId = state.session.userId;

  const wasIdleLocked = state.idleLock.isOpen;
  clearPortalStorageOnLogout();

  if (wasDemo) {
    clearPendingResetMasterKey();
    clearInMemoryKey();
    resetAllParticipantStores({ preserveDemoDefaults: true });
    setActiveUserId(state.session.userId);
    runLogoutHooks();
    await clearSessionKeyFromDB(prevUserId);
    if ((prevUserId || null) !== (state.session.userId || null)) {
      closeDatabase(prevUserId);
    }
  } else {
    clearParticipantWorkspace({ signedOut: true });
    // Signing out from the lock screen doesn't open the device: the browser may
    // still remember the sign-in that the lock is there to block.
    state.idleLock.isOpen = wasIdleLocked;
    if (prevView === "view-wallet" || prevView === "view-tasks") {
      state.unavailableScreen = null;
      showView("view-tasks");
    }
    await destroyParticipantDatabase(prevUserId);
  }

  if (
    typeof window !== "undefined" &&
    window.keycloakInstance &&
    typeof window.keycloakInstance.logout === "function"
  ) {
    try {
      await window.keycloakInstance.logout();
    } catch (err) {
      console.warn("Keycloak logout failed:", err);
    }
  }
}
