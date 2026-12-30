import { sanitizeReturnUrl } from "ui/session";
import { resolveAssetUrl } from "../utils/url";
import {
  KEYCLOAK_BUILD_ENV,
  resolveKeycloakConfig,
  setKeycloakClient,
} from "./keycloak.js";
import {
  consumeWebReturnUrl,
  setSessionEndedHandler,
  syncKeycloakClientWithCoordinator,
} from "./sessionCoordinator.js";
import {
  registerReadinessRechecker,
  startWorkspaceCrossTabSync,
} from "./workspaceCrossTab.js";

const CHALLENGE_ERROR_CODES = new Set([
  "interaction_required",
  "login_required",
  "consent_required",
  "mfa_required",
  "additional_proof_required",
  "access_denied",
]);

function isIdentityChallengeError(err) {
  if (!err) {
    return false;
  }
  const code = String(err.error || err.code || "")
    .trim()
    .toLowerCase();
  if (CHALLENGE_ERROR_CODES.has(code)) {
    return true;
  }
  const message = String(err.error_description || err.message || "");
  return /additional proof|mfa|challenge|step-up|interaction_required|login_required/i.test(
    message
  );
}

/**
 * Creates the Keycloak client, restores an existing SSO session (check-sso,
 * authorization code + PKCE S256) and keeps the auth store's typed
 * `IdentityReadinessState` (`initializing` -> `ready` | `challenge` | `unavailable`,
 * or `rechecking` -> `ready` | `challenge` | `unavailable`) in step with it.
 *
 * Never throws: when Keycloak is misconfigured or unreachable the store enters
 * `unavailable`, nobody is signed in, and the sign-in page supports in-app
 * recheck without reloading the page.
 *
 * @param {object} deps
 * @param {ReturnType<import("../stores/auth").useAuthStore>} deps.authStore
 * @param {new (config: object) => any} deps.Keycloak - keycloak-js constructor
 * @param {Record<string, unknown>} [deps.env] - build env (`KEYCLOAK_BUILD_ENV`)
 * @param {() => void} [deps.onSessionEnded] - called when the session ends or
 *   can no longer be refreshed, so the app can route to sign-in.
 * @param {boolean} [deps.isRecheck] - true when invoked from in-app `recheckReadiness()`
 * @returns {Promise<boolean>} whether a user is signed in
 */
function handleKeycloakInitError(authStore, err) {
  console.error("Keycloak initialisation failed:", err);
  if (isIdentityChallengeError(err)) {
    const detail =
      err?.error_description ||
      err?.message ||
      "Additional verification is required before workspace access can be granted.";
    authStore.authError = null;
    authStore.setIdentityReadiness?.("challenge", detail);
    authStore.clearAuth();
    return false;
  }
  setKeycloakClient(null);
  syncKeycloakClientWithCoordinator(null);
  const unavailableMessage =
    "The sign-in service is unavailable. Try again later or contact your administrator.";
  authStore.authError = unavailableMessage;
  authStore.setIdentityReadiness?.("unavailable", unavailableMessage);
  authStore.clearAuth();
  return false;
}

/**
 * @param {{
 *   authStore: any,
 *   Keycloak: any,
 *   env?: Record<string, unknown>,
 *   onSessionEnded?: (ctx?: any) => void,
 *   isRecheck?: boolean,
 * }} options
 */
export async function initKeycloakAuth({
  authStore,
  Keycloak,
  env = KEYCLOAK_BUILD_ENV,
  onSessionEnded = () => {},
  isRecheck = false,
}) {
  registerReadinessRechecker(() =>
    initKeycloakAuth({
      authStore,
      Keycloak,
      env,
      onSessionEnded,
      isRecheck: true,
    })
  );

  authStore.setIdentityReadiness?.(
    isRecheck ? "rechecking" : "initializing",
    null
  );

  let config;
  try {
    config = resolveKeycloakConfig(env);
  } catch (err) {
    authStore.authError = err.message;
    authStore.setIdentityReadiness?.("unavailable", err.message);
    authStore.clearAuth();
    return false;
  }

  const keycloak = new Keycloak(config);
  setSessionEndedHandler((ctx) => {
    authStore.expireSession(ctx?.returnUrl);
    onSessionEnded(ctx);
  });
  setKeycloakClient(keycloak);
  syncKeycloakClientWithCoordinator(keycloak);

  try {
    const authenticated = await keycloak.init({
      onLoad: "check-sso",
      pkceMethod: "S256",
      silentCheckSsoRedirectUri: resolveAssetUrl("silent-check-sso.html"),
    });
    if (authenticated) {
      authStore.setAuth(keycloak);
      return true;
    }
    authStore.authError = null;
    authStore.setIdentityReadiness?.("ready", null);
    authStore.clearAuth();
    return false;
  } catch (err) {
    return handleKeycloakInitError(authStore, err);
  }
}

function buildE2eProxyTokenParsed(session) {
  return {
    sub: session.user_id || "",
    preferred_username: session.username || session.user_id || "",
    tenant_id: session.tenant_id || "",
    site_id: session.site_ids || [],
    study_ids: session.study_ids || ["*"],
    realm_access: { roles: session.roles || [] },
    exp: Math.floor(Date.now() / 1000) + 3600,
  };
}

async function bootstrapE2eProxyAuth(authStore, handleSessionEnded) {
  try {
    const resp = await fetch("/__e2e__/session", {
      credentials: "same-origin",
    });
    if (resp.ok) {
      const session = await resp.json();
      authStore.setAuth({
        authenticated: Boolean(session.authenticated),
        token: "e2e-signing-proxy-session",
        tokenParsed: buildE2eProxyTokenParsed(session),
      });
    }
  } catch (err) {
    console.error("E2E signing proxy session bootstrap failed:", err);
  }
  setSessionEndedHandler(handleSessionEnded);
  startWorkspaceCrossTabSync((event) => {
    authStore.convergeSessionFromRemote(event);
  });
}

function resolveCleanedAppPath() {
  const base = (import.meta.env.BASE_URL || "/").replace(/\/$/, "");
  const { pathname, search, hash } = window.location;
  const path = pathname.startsWith(base)
    ? pathname.slice(base.length)
    : pathname;
  return { path, currentTarget: `${path || "/"}${search}${hash}` };
}

async function navigateAfterOidcBootstrap(authStore, router, mountedEarly) {
  if (!authStore.isAuthenticated && mountedEarly) return;
  const { path, currentTarget } = resolveCleanedAppPath();
  const rawRedirect = router.currentRoute.value?.query?.redirect;
  const queryRedirect = sanitizeReturnUrl(
    typeof rawRedirect === "string" ? rawRedirect : ""
  );
  const isLanding = !path || path === "/" || path === "/login";
  const savedReturnUrl =
    authStore.isAuthenticated && isLanding
      ? queryRedirect || consumeWebReturnUrl()
      : null;
  await router.replace(savedReturnUrl || currentTarget);
}

export async function bootstrapNonDemoAuth({
  authStore,
  router,
  handleSessionEnded,
  mountRouterAndApp,
}) {
  let mountedEarly = false;
  if (import.meta.env.VITE_E2E_PROXY_AUTH === "true") {
    await bootstrapE2eProxyAuth(authStore, handleSessionEnded);
  } else {
    authStore.setIdentityReadiness("initializing");
    setSessionEndedHandler(handleSessionEnded);
    startWorkspaceCrossTabSync((event) => {
      authStore.convergeSessionFromRemote(event);
    });
    mountedEarly = true;
    await mountRouterAndApp();
    const { default: Keycloak } = await import("keycloak-js");
    await initKeycloakAuth({
      authStore,
      Keycloak,
      onSessionEnded: handleSessionEnded,
    });
  }
  await navigateAfterOidcBootstrap(authStore, router, mountedEarly);
}
