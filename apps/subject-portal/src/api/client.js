// Gateway API dispatch and the typed fetch helpers built on it.
import {
  CHANGE_REASON_HEADER,
  encodeChangeReason,
  ensureEncodedChangeReasonHeader,
  extractProblemDetail,
  extractProblemErrorCode,
} from "ui/transport";
import { isStepUpAuthFailure } from "ui/session";
import {
  ensurePortalSessionToken,
  expirePortalSession,
  refreshPortalSessionOnUnauthorized,
} from "../features/auth.js";
import { state } from "../stores/state.js";
import { isDemoBuild } from "../utils/demoMode.js";

// Where the portal sends API calls. In the Vite dev server this is the portal's own origin, and its /api proxy forwards
// to the gateway, which sends no CORS headers (#5451); demo builds resolve to same-origin for MSW interception, while
// standard builds and tests default to the gateway's published port.
export function getApiBaseUrl() {
  const configured = import.meta.env?.VITE_API_BASE_URL;
  if (configured) {
    return configured.replace(/\/+$/, "");
  }
  if (import.meta.env.MODE === "demo") {
    return typeof globalThis.location?.origin === "string" &&
      globalThis.location.origin.startsWith("http")
      ? globalThis.location.origin.replace(/\/+$/, "")
      : "";
  }
  if (
    isDemoBuild() &&
    typeof globalThis.location?.origin === "string" &&
    globalThis.location.origin.startsWith("http")
  ) {
    return globalThis.location.origin.replace(/\/+$/, "");
  }
  return "http://localhost:8000";
}

// Auth Fetch Helpers
export async function fetchAssignments(subjectId) {
  return await dispatchApi(`assignments/subject/${subjectId}`);
}

export async function fetchAssignedInstruments(subjectId) {
  return await dispatchApi(`subjects/${subjectId}/instruments`);
}

export async function fetchInstrument(id) {
  return await dispatchApi(`instruments/${id}`);
}

export async function fetchCompliance(subjectId) {
  return await dispatchApi(`subjects/${subjectId}/compliance`);
}

export async function fetchNotifications(subjectId) {
  return await dispatchApi(`subjects/${subjectId}/notifications`);
}

export function isAuthenticatedSession() {
  return !!(state.session.token && !state.session.isOfflineMode);
}

export function buildParticipantStudyEndpoint(studyKey, subPath) {
  const cleanSubPath = String(subPath || "").replace(/^\/+/, "");
  return `api/v1/participant/studies/${encodeURIComponent(studyKey)}/${cleanSubPath}`;
}

// API Call helper
export async function dispatchApi(endpoint, options = {}) {
  let cleanEndpoint = endpoint;
  if (cleanEndpoint.startsWith("/")) {
    cleanEndpoint = cleanEndpoint.substring(1);
  }

  const apiBaseUrl = getApiBaseUrl();
  let url;
  if (cleanEndpoint.startsWith("api/v1/")) {
    url = `${apiBaseUrl}/${cleanEndpoint}`;
  } else if (
    cleanEndpoint.startsWith("payments/") ||
    cleanEndpoint.startsWith("participant/")
  ) {
    url = `${apiBaseUrl}/api/v1/${cleanEndpoint}`;
  } else {
    url = `${apiBaseUrl}/api/v1/interop/${cleanEndpoint}`;
  }

  const callerHeaders = { ...(options.headers || {}) };
  const explicitChangeReason =
    callerHeaders[CHANGE_REASON_HEADER] ?? callerHeaders["x-change-reason"];
  delete callerHeaders["x-change-reason"];

  const defaultHeaders = {
    "Content-Type": "application/json",
  };

  if (explicitChangeReason) {
    callerHeaders[CHANGE_REASON_HEADER] =
      ensureEncodedChangeReasonHeader(explicitChangeReason);
  } else if (options.change_reason) {
    defaultHeaders[CHANGE_REASON_HEADER] = encodeChangeReason(
      options.change_reason
    );
  }

  const {
    _retriedAfterRefresh = false,
    change_reason: _omittedChangeReason,
    ...fetchOptions
  } = options;

  if (
    !_retriedAfterRefresh &&
    !state.session.isOfflineMode &&
    !state.session.isDemoMode &&
    typeof window !== "undefined" &&
    window.keycloakInstance
  ) {
    await ensurePortalSessionToken(30);
  }

  if (state.session.token) {
    defaultHeaders["Authorization"] = `Bearer ${state.session.token}`;
  }

  const mergedHeaders = { ...defaultHeaders, ...callerHeaders };
  if (fetchOptions.body instanceof FormData) {
    delete mergedHeaders["Content-Type"];
    delete mergedHeaders["content-type"];
  }

  try {
    const res = await fetch(url, {
      ...fetchOptions,
      headers: mergedHeaders,
    });

    if (!res.ok) {
      let errBody = "";
      let parsed = null;
      try {
        parsed = await res.json();
        if (
          parsed &&
          typeof parsed === "object" &&
          parsed.detail &&
          typeof parsed.detail === "object" &&
          !Array.isArray(parsed.detail)
        ) {
          errBody =
            parsed.detail.message ||
            parsed.detail.reason ||
            `Validation error (${res.status})`;
        } else {
          errBody = extractProblemDetail(parsed);
        }
      } catch {
        // ignored
      }

      const isParticipantStepUpFailure =
        res.status === 401 &&
        typeof url === "string" &&
        url.includes("/api/v1/participant/auth/signature-verification");

      if (
        res.status === 401 &&
        !isStepUpAuthFailure(url, res.status, parsed) &&
        !isParticipantStepUpFailure
      ) {
        if (!_retriedAfterRefresh) {
          const refreshResult = await refreshPortalSessionOnUnauthorized();
          if (refreshResult.ok && refreshResult.token) {
            const nextHeaders = { ...(options.headers || {}) };
            delete nextHeaders.Authorization;
            delete nextHeaders.authorization;
            return await dispatchApi(endpoint, {
              ...options,
              headers: nextHeaders,
              _retriedAfterRefresh: true,
            });
          }
        } else {
          expirePortalSession();
        }
      }

      const apiErr = new Error(errBody || `HTTP Error ${res.status}`);
      apiErr.status = res.status;
      apiErr.code =
        extractProblemErrorCode(parsed) ??
        (typeof parsed?.title === "string" ? parsed.title : null);
      apiErr.data = parsed;
      apiErr.isValidationError = res.status === 400 || res.status === 422;
      throw apiErr;
    }
    return await res.json();
  } catch (err) {
    console.warn(
      `Gateway API call '${endpoint}' failed (running in sandbox/offline mode):`,
      err.message
    );
    throw err;
  }
}
