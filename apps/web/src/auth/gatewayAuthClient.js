/**
 * Typed OIDC identity readiness states for Cadence Workspace (`WORK-FEAT-711`).
 * @typedef {"initializing" | "challenge" | "unavailable" | "rechecking" | "ready"} IdentityReadinessState
 */
export const IDENTITY_READINESS_STATES = Object.freeze([
  "initializing",
  "challenge",
  "unavailable",
  "rechecking",
  "ready",
]);

/** Gateway #6580 RFC 9457 problem codes requiring deterministic session/readiness convergence. */
export const GATEWAY_SESSION_POLICY_CODES = new Set([
  "SESSION_INACTIVITY_TIMEOUT",
  "SESSION_ABSOLUTE_CEILING_EXCEEDED",
  "PRIVILEGED_MFA_REQUIRED",
  "PRIVILEGED_AUTH_TIME_REQUIRED",
  "PRIVILEGED_SESSION_ID_REQUIRED",
  "PRIVILEGED_REAUTH_REQUIRED",
  "ACCESS_TOKEN_EXPIRED",
  "ACCESS_TOKEN_LIFETIME_EXCEEDED",
  "K.Authority.Revoked",
  "K.Authority.FreshnessUnavailable",
  "K.Authority.SessionControlUnavailable",
]);

/** Terminal #6580 problem codes that converge immediately without retrying the dead session. */
export const TERMINAL_GATEWAY_SESSION_CODES = new Set([
  "SESSION_INACTIVITY_TIMEOUT",
  "SESSION_ABSOLUTE_CEILING_EXCEEDED",
  "PRIVILEGED_MFA_REQUIRED",
  "PRIVILEGED_AUTH_TIME_REQUIRED",
  "PRIVILEGED_SESSION_ID_REQUIRED",
  "PRIVILEGED_REAUTH_REQUIRED",
  "K.Authority.Revoked",
  "K.Authority.FreshnessUnavailable",
  "K.Authority.SessionControlUnavailable",
]);

const CHALLENGE_PROBLEM_CODES = new Set([
  "PRIVILEGED_MFA_REQUIRED",
  "PRIVILEGED_REAUTH_REQUIRED",
  "PRIVILEGED_AUTH_TIME_REQUIRED",
  "PRIVILEGED_SESSION_ID_REQUIRED",
]);

const UNAVAILABLE_PROBLEM_CODES = new Set([
  "K.Authority.FreshnessUnavailable",
  "K.Authority.SessionControlUnavailable",
]);

/** Extracts a canonical RFC 9457 problem code from a gateway error payload. */
export function extractGatewayProblemCode(errorBody) {
  if (!errorBody || typeof errorBody !== "object") return null;
  const body =
    /** @type {{ code?: unknown, error?: unknown, error_code?: unknown }} */ (
      errorBody
    );
  const raw = body.code ?? body.error ?? body.error_code;
  return typeof raw === "string" && raw.trim().length > 0 ? raw.trim() : null;
}

/** True when the URL targets one of PR #6580's gateway auth control-plane endpoints. */
export function isGatewayAuthControlRequest(url) {
  const text = String(url || "");
  return (
    text.includes("/api/v1/auth/logout") ||
    text.includes("/api/v1/auth/revoke") ||
    text.includes("/api/v1/auth/refresh")
  );
}

/** Maps a gateway RFC 9457 problem code to `IdentityReadinessState` and user notice. */
export function resolveReadinessForGatewayProblem(code, detail = null) {
  if (CHALLENGE_PROBLEM_CODES.has(code)) {
    return {
      readiness: "challenge",
      eventType: "challenge_required",
      notice:
        detail ||
        "Additional authentication proof (MFA) is required before privileged workspace access can continue.",
    };
  }
  if (UNAVAILABLE_PROBLEM_CODES.has(code)) {
    return {
      readiness: "unavailable",
      eventType: "authority_unavailable",
      notice:
        detail ||
        "Session and authority verification is temporarily unavailable. Recheck readiness without reloading the page.",
    };
  }
  if (code === "SESSION_INACTIVITY_TIMEOUT") {
    return {
      readiness: "challenge",
      eventType: "idle_timeout",
      notice:
        "Your privileged session was cleared after 15 minutes of inactivity. Sign in again to continue.",
    };
  }
  if (code === "SESSION_ABSOLUTE_CEILING_EXCEEDED") {
    return {
      readiness: "challenge",
      eventType: "session_expired",
      notice:
        "Your privileged session reached the 8-hour maximum duration. Sign in again to continue.",
    };
  }
  if (code === "K.Authority.Revoked") {
    return {
      readiness: "challenge",
      eventType: "revoked",
      notice:
        "Your session or delegated authority was revoked. Sign in again to establish a verified session.",
    };
  }
  return {
    readiness: "challenge",
    eventType: "session_expired",
    notice:
      detail ||
      "Your session expired and was cleared. Sign in again to continue.",
  };
}

/** Formats an accessible status banner message for cross-tab convergence events. */
export function resolveCrossTabNoticeForReason(type, reason) {
  if (
    type === "idle_timeout" ||
    reason === "SESSION_INACTIVITY_TIMEOUT" ||
    reason === "idle_timeout"
  ) {
    return "Session ended in another tab. Your privileged session was cleared after 15 minutes of inactivity.";
  }
  if (type === "revoked" || reason === "K.Authority.Revoked") {
    return "Session ended in another tab. Your privileged session or delegated authority was revoked.";
  }
  if (type === "challenge_required" || CHALLENGE_PROBLEM_CODES.has(reason)) {
    return "Session paused in another tab. Additional MFA verification is required before continuing.";
  }
  if (
    type === "authority_unavailable" ||
    UNAVAILABLE_PROBLEM_CODES.has(reason)
  ) {
    return "Session verification became unavailable in another tab. Recheck identity readiness before continuing.";
  }
  return "Session ended in another tab. Your privileged session was cleared after sign-out or 15 minutes of inactivity.";
}

function resolveGatewayEndpoint(path) {
  const base = import.meta.env?.VITE_API_BASE_URL || "http://localhost:8000";
  return !base || base === "/"
    ? path
    : `${String(base).replace(/\/+$/, "")}${path}`;
}

/** Calls PR #6580's `POST /api/v1/auth/logout` endpoint. */
export async function postGatewayAuthLogout(
  options = {},
  fetchImpl = globalThis.fetch
) {
  const accessToken = options?.accessToken || null;
  if (!accessToken || typeof fetchImpl !== "function") {
    return { ok: false, status: 0 };
  }
  const response = await fetchImpl(
    resolveGatewayEndpoint("/api/v1/auth/logout"),
    {
      method: "POST",
      headers: {
        Authorization: `Bearer ${accessToken}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        family_id: options.familyId || null,
        idp_refresh_token: options.idpRefreshToken || null,
        all_sessions: options.allSessions !== false,
        reason: options.reason || "USER_LOGOUT",
      }),
    }
  );
  return { ok: response.ok, status: response.status };
}

/** Notifies the auth store on PR #6580 RFC 9457 session/authority problem codes. */
export async function notifyGatewaySessionProblem(
  status,
  errorBody,
  url,
  getAuthStore
) {
  if (isGatewayAuthControlRequest(url)) return null;
  const code = extractGatewayProblemCode(errorBody);
  if (!code || !GATEWAY_SESSION_POLICY_CODES.has(code)) return null;
  try {
    await getAuthStore().handleGatewaySessionProblem?.(status, errorBody);
  } catch {
    /* Pinia store not active */
  }
  return code;
}

/** Checks a 401 body for terminal #6580 problem codes; notifies and returns `{ code, terminal }`. */
export async function inspectUnauthorizedGatewayProblem(
  url,
  errorBody,
  getAuthStore
) {
  const code = extractGatewayProblemCode(errorBody);
  const terminal = Boolean(code && TERMINAL_GATEWAY_SESSION_CODES.has(code));
  if (terminal) {
    await notifyGatewaySessionProblem(401, errorBody, url, getAuthStore);
  }
  return { code, terminal };
}

/** Inspects a gateway 401/403/503 response for subscription or session policy codes. */
export async function inspectGatewayPolicyResponse(
  response,
  url,
  { isStepUpFailure, onSubscriptionExpired, onSessionProblem }
) {
  const status = response.status;
  if (status !== 401 && status !== 403 && status !== 503) return;
  const errBody = await response
    .clone()
    .json()
    .catch(() => null);
  if (status === 403) onSubscriptionExpired(403, errBody);
  if (isStepUpFailure(url, status, errBody)) return;
  const problemCode = extractGatewayProblemCode(errBody);
  if (
    problemCode &&
    (status !== 401 || TERMINAL_GATEWAY_SESSION_CODES.has(problemCode))
  ) {
    await onSessionProblem(status, errBody, url);
  }
}

/** Calls PR #6580's `POST /api/v1/auth/revoke` endpoint. */
export async function postGatewayAuthRevoke(
  { accessToken = null, familyId = null, reason = "USER_REVOKED" } = {},
  fetchImpl = globalThis.fetch
) {
  if (!accessToken || typeof fetchImpl !== "function") {
    return { ok: false, status: 0 };
  }
  const response = await fetchImpl(
    resolveGatewayEndpoint("/api/v1/auth/revoke"),
    {
      method: "POST",
      headers: {
        Authorization: `Bearer ${accessToken}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        family_id: familyId || null,
        reason: reason || "USER_REVOKED",
      }),
    }
  );
  return { ok: response.ok, status: response.status };
}

/** Calls PR #6580's `POST /api/v1/auth/refresh` endpoint. */
export async function postGatewayAuthRefresh(
  { refreshToken = null, idpRefreshToken = null } = {},
  fetchImpl = globalThis.fetch
) {
  if (!refreshToken || typeof fetchImpl !== "function") {
    return { ok: false, status: 0, data: null };
  }
  const response = await fetchImpl(
    resolveGatewayEndpoint("/api/v1/auth/refresh"),
    {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        refresh_token: refreshToken,
        idp_refresh_token: idpRefreshToken || null,
      }),
    }
  );
  const data = await response.json().catch(() => null);
  return { ok: response.ok, status: response.status, data };
}
