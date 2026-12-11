/**
 * Mock Gateway Simulator and Local HMAC Verification Engine.
 * Emulates API Gateway path-prefix stripping, 403 Subject-role route blocking,
 * and dual-signature header validation using browser Crypto APIs.
 */

import { verifyGatewaySignature } from "./signing.js";

export { verifyGatewaySignature };

export const VALID_SERVICE_PREFIXES = [
  "designer/",
  "execution/",
  "etmf/",
  "interop/",
  "ctms/",
  "notifications/",
  "quality/",
  "safety/",
  "tickets/",
  "eisf/",
  "org/",
  "econsent/",
  "terminology/",
  "dictionary/",
  "cdisc/",
  "usdm/",
  "ecoa/",
  "events/",
];

export const VALID_API_PREFIXES = ["api/v1/", "api/v2/", "health", "me"];

export const SIGNATURE_GATED_PATTERNS = [
  "approve",
  "sign-off",
  "unblind",
  "randomize",
  "queries/sync",
  "close",
  "sign",
  "capture-consent",
];

/**
 * Canonical signed endpoints from docs/SDLC/Signature_Token_Cryptographic_Contract.md
 * (generated from RequireElectronicSignature call sites across all .NET hosts).
 */
export const SIGNED_ENDPOINT_CONTRACTS = Object.freeze([
  Object.freeze({ method: "POST", path: "/api/v1/ctms/doa/sign-off" }),
  Object.freeze({
    method: "GET",
    path: "/api/v1/ctms/doa/sites/{site_id}/export-pdf",
  }),
  Object.freeze({ method: "POST", path: "/api/v1/ctms/letters/compile" }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/ctms/monitoring-visits/{visit_id}/sign-off",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/ctms/startup/matrix/batch-certify",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/ctms/startup/sites/{siteId}/greenlight/certify",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/econsent/templates/{template_id}/capture-consent",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/econsent/templates/{template_id}/versions/{version_index}/capture-consent",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/etmf/documents/{document_id}/sign-off",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/etmf/intelligence/qc-review/{doc_id}",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/imaging/adjudications/{sessionId}/chair-adjudicate",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/interop/esource/reconcile/accept",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/interop/esource/reconcile/batch-accept",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/interop/esource/reconcile/batch-reject",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/interop/esource/reconcile/reject",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/ai/tasks/{key}/versions/{version}/qualification",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/execution/forms/{formId}/signatures",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/artifact-versions/{artifactVersionRef}/review",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/library-items/{itemRef}/approve",
  }),
  Object.freeze({ method: "POST", path: "/api/v1/kernel/locks" }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/locks/{lockRef}/release",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/proposals/{proposalRef}/approval",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/protocol-versions/{versionRef}/approve",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/protocol-versions/{versionRef}/withdraw",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/studies/{studyRef}/withdraw",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/validation/findings/{findingRef}/accept",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/kernel/validation/findings/{findingRef}/explain",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/training/assignments/{assignment_id}/complete",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/payments/invoices/batch-compile",
  }),
  Object.freeze({ method: "POST", path: "/api/v1/payments/invoices/compile" }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/payments/invoices/{id}/approve",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/payments/invoices/{id}/remittance-advice/sign",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/safety/dsur/{id}/approve",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/safety/periodic-reports/{id}/approve",
  }),
  Object.freeze({ method: "POST", path: "/api/v1/tickets/{ticket_id}/sign" }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/allocate/rtsm/kits/seed-inventory",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/allocate/unblinding/emergency",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/atlas/startup/greenlight/certify",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/participant/studies/{studyKey}/consent",
  }),
  Object.freeze({
    method: "POST",
    path: "/api/v1/participant/studies/{studyKey}/consent/withdraw",
  }),
]);

const COMPILED_SIGNED_ENDPOINT_CONTRACTS = SIGNED_ENDPOINT_CONTRACTS.map(
  (entry) => {
    const normalized = entry.path.replace(/^\/+/, "").toLowerCase();
    const pattern = normalized
      .split("/")
      .map((seg) =>
        seg.startsWith("{") && seg.endsWith("}")
          ? "[^/]+"
          : seg.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")
      )
      .join("/");
    return {
      method: entry.method.toUpperCase(),
      regex: new RegExp(`^${pattern}$`),
    };
  }
);

/**
 * Checks if a route path + HTTP method matches the canonical signature contract or legacy gated patterns.
 *
 * @param {string} pathLower - Lowercase HTTP route path.
 * @param {string} [methodUpper="POST"] - Uppercase HTTP method.
 * @returns {boolean} True if signature-gated.
 */
export function isPathSignatureGated(pathLower, methodUpper = "POST") {
  if (!pathLower) return false;
  const cleanPath = stripGatewayPathPrefix(pathLower.replace(/^\/+/, ""));
  const method = (methodUpper || "POST").toUpperCase();

  for (const contract of COMPILED_SIGNED_ENDPOINT_CONTRACTS) {
    if (contract.method === method && contract.regex.test(cleanPath)) {
      return true;
    }
  }

  const isMutation = ["POST", "PUT", "DELETE", "PATCH"].includes(method);
  if (!isMutation) return false;

  if (cleanPath.includes("capture-consent")) return true;
  if (cleanPath.includes("econsent")) return false; // eConsent handles internal subject consent

  for (const pattern of SIGNATURE_GATED_PATTERNS) {
    if (pattern === "sign") {
      const segments = cleanPath.split("/");
      if (segments.includes("sign") || cleanPath.endsWith("/sign")) {
        return true;
      }
    } else if (cleanPath.includes(pattern)) {
      return true;
    }
  }
  return false;
}

/**
 * Checks if a route path is whitelisted for Subject (patient) role.
 *
 * @param {string} pathLower - Lowercase HTTP route path.
 * @param {string} methodUpper - Uppercase HTTP method.
 * @param {string|null} [userId=null] - Authenticated user identifier.
 * @returns {boolean} True if whitelisted for Subject principal.
 */
export function isWhitelistedSubjectRoute(
  pathLower,
  methodUpper,
  userId = null
) {
  if (!pathLower) return false;
  if (pathLower === "health" || pathLower === "me") return true;

  // eConsent endpoints
  if (
    pathLower.startsWith("econsent") ||
    pathLower.startsWith("api/v1/econsent")
  ) {
    return true;
  }

  // Payments endpoints
  if (
    pathLower.startsWith("payments") ||
    pathLower.startsWith("api/v1/payments")
  ) {
    return true;
  }

  // Normalize interop prefix
  const normalizedPath = pathLower.startsWith("interop/")
    ? pathLower.slice("interop/".length)
    : pathLower;

  const parts = normalizedPath.split("/").filter(Boolean);

  if (parts.length === 5) {
    // POST /api/v1/interop/epro/submit or epro/sync or GET /api/v1/interop/instruments
    if (parts[0] === "api" && parts[1] === "v1" && parts[2] === "interop") {
      if (
        parts[3] === "epro" &&
        (parts[4] === "submit" || parts[4] === "sync") &&
        methodUpper === "POST"
      ) {
        return true;
      }
      if (parts[3] === "instruments" && methodUpper === "GET") {
        return true;
      }
    }
  }

  if (parts.length === 6) {
    if (parts[0] === "api" && parts[1] === "v1" && parts[2] === "interop") {
      // GET /api/v1/interop/assignments/subject/{authenticated-subject-id}
      if (
        parts[3] === "assignments" &&
        parts[4] === "subject" &&
        methodUpper === "GET"
      ) {
        if (!userId || parts[5] === userId.toLowerCase()) {
          return true;
        }
      }
      // GET /api/v1/interop/subjects/{id}/instruments|compliance|notifications
      if (
        parts[3] === "subjects" &&
        (parts[5] === "instruments" ||
          parts[5] === "compliance" ||
          parts[5] === "notifications") &&
        methodUpper === "GET"
      ) {
        if (!userId || parts[4] === userId.toLowerCase()) {
          return true;
        }
      }
      // POST /api/v1/interop/notifications/{id}/acknowledge
      if (
        parts[3] === "notifications" &&
        parts[5] === "acknowledge" &&
        methodUpper === "POST"
      ) {
        return true;
      }
    }
  }

  return false;
}

/**
 * Strips gateway service prefix from path if present.
 *
 * @param {string} path - Request path.
 * @returns {string} Stripped downstream path.
 */
export function stripGatewayPathPrefix(path) {
  if (!path) return "";
  for (const prefix of VALID_SERVICE_PREFIXES) {
    if (path.startsWith(prefix)) {
      return path.slice(prefix.length);
    }
  }
  return path;
}

/**
 * Validates whether a request path has a valid gateway prefix.
 *
 * @param {string} path - Request path.
 * @returns {boolean} True if valid path prefix.
 */
export function isValidGatewayPathPrefix(path) {
  if (!path || path === "health" || path === "me") return true;
  for (const prefix of VALID_SERVICE_PREFIXES) {
    if (path.startsWith(prefix)) return true;
  }
  for (const prefix of VALID_API_PREFIXES) {
    if (path.startsWith(prefix)) return true;
  }
  return false;
}

/**
 * Validates incoming gateway request.
 * Performs:
 * 1. Path-prefix validation & stripping
 * 2. 403 Forbidden Subject role-based route blocking
 * 3. Dual-signature header validation (X-Sig-Token & X-Gateway-Signature)
 *
 * The simulator holds no gateway secret of its own. A request carrying an X-Gateway-Signature is verified only
 * against `options.secret`; without one it is rejected, so a mock can never accept a signature it cannot check.
 *
 * @param {Request|Object} req - Intercepted Request object or simulated request object.
 * @param {Object} [options={}] - Custom options.
 * @param {string} [options.secret] - Test secret to verify X-Gateway-Signature against.
 * @returns {Promise<Object>} { valid: boolean, status: number, body: Object, strippedPath: string }
 */
export async function validateGatewayRequest(req, options = {}) {
  const secret = options.secret;

  // Extract URL & path
  let urlStr =
    typeof req.url === "string" ? req.url : req.url?.toString() || "";
  let methodUpper = (req.method || "GET").toUpperCase();

  const baseOrigin =
    typeof globalThis.location?.origin === "string" &&
    globalThis.location.origin.startsWith("http")
      ? globalThis.location.origin
      : "http://localhost";
  let url;
  try {
    url = new URL(urlStr, baseOrigin);
  } catch {
    url = new URL(`${baseOrigin}/${urlStr}`);
  }

  const rawPath = url.pathname.replace(/^\/+/, "");
  const pathLower = rawPath.toLowerCase();

  // 1. Path prefix validation
  if (!isValidGatewayPathPrefix(rawPath)) {
    console.error(
      `[MSW Mock Gateway] Invalid path prefix intercepted: "${rawPath}"`
    );
    return {
      valid: false,
      status: 400,
      body: {
        detail: `Invalid gateway path prefix: ${rawPath.split("/")[0]}`,
        error: "INVALID_PATH_PREFIX",
      },
      strippedPath: rawPath,
    };
  }

  const strippedPath = stripGatewayPathPrefix(rawPath);

  // Extract Headers
  const getHeader = (name) => {
    if (!req.headers) return null;
    if (typeof req.headers.get === "function") {
      return req.headers.get(name) || req.headers.get(name.toLowerCase());
    }
    const keys = Object.keys(req.headers);
    const key = keys.find((k) => k.toLowerCase() === name.toLowerCase());
    return key ? req.headers[key] : null;
  };

  // Extract User ID and Roles
  let userId =
    getHeader("X-User-Id") ||
    getHeader("x-user-id") ||
    options.defaultUserId ||
    "";
  let rolesStr =
    getHeader("X-User-Roles") ||
    getHeader("x-user-roles") ||
    getHeader("X-Mock-Roles") ||
    options.defaultRoles ||
    "";

  // If Bearer token present, try decoding JWT claims if missing roles/userId
  const authHeader = getHeader("Authorization") || getHeader("authorization");
  if (authHeader && authHeader.startsWith("Bearer ")) {
    const token = authHeader.split(" ")[1];
    try {
      const parts = token.split(".");
      if (parts.length === 3) {
        const payloadJson = JSON.parse(
          atob(parts[1].replace(/-/g, "+").replace(/_/g, "/"))
        );
        if (!userId) userId = payloadJson.sub || payloadJson.userId || "";
        if (!rolesStr) {
          const rList = [];
          if (payloadJson.realm_access?.roles) {
            rList.push(...payloadJson.realm_access.roles);
          }
          if (payloadJson.roles) {
            if (Array.isArray(payloadJson.roles))
              rList.push(...payloadJson.roles);
            else rList.push(payloadJson.roles);
          }
          rolesStr = rList.join(",");
        }
      }
    } catch {
      // Ignore token parse failure
    }
  }

  const rolesList = rolesStr
    .split(",")
    .map((r) => r.trim().toLowerCase())
    .filter(Boolean);

  // 2. Role-based route blocking for Subject role
  if (rolesList.includes("subject")) {
    const isWhitelisted = isWhitelistedSubjectRoute(
      pathLower,
      methodUpper,
      userId
    );
    if (!isWhitelisted) {
      console.error(
        `[MSW Mock Gateway] 403 Forbidden: Subject role attempted to access administrative route: "${rawPath}"`
      );
      return {
        valid: false,
        status: 403,
        body: {
          detail:
            "Access denied: Subject principal is not authorized to access this route",
        },
        strippedPath,
      };
    }
  }

  // 3. Signature Gating & Dual-Signature Header Validation
  const isGated = isPathSignatureGated(pathLower, methodUpper);

  if (isGated) {
    const sigToken = getHeader("X-Sig-Token") || getHeader("x-sig-token");
    if (!sigToken) {
      console.error(
        `[MSW Mock Gateway] Missing or invalid e-signature header (X-Sig-Token) for signature-gated route: "${rawPath}"`
      );
      return {
        valid: false,
        status: 401,
        body: {
          detail: "REAUTHENTICATION_REQUIRED",
          error: "REAUTHENTICATION_REQUIRED",
          message:
            "Missing or invalid electronic signature header (X-Sig-Token) for signature-gated operation",
        },
        strippedPath,
      };
    }
  }

  // Gateway Identity Signature Validation (X-Gateway-Signature)
  const gatewaySig =
    getHeader("X-Gateway-Signature") || getHeader("x-gateway-signature");
  if (gatewaySig) {
    if (!secret) {
      console.error(
        "[MSW Mock Gateway] X-Gateway-Signature present but the mock gateway has no secret to verify it"
      );
      return {
        valid: false,
        status: 401,
        body: { detail: "Invalid gateway signature" },
        strippedPath,
      };
    }
    const timestamp =
      getHeader("X-Gateway-Timestamp") ||
      getHeader("x-gateway-timestamp") ||
      "";
    const version =
      getHeader("X-Signature-Version") ||
      getHeader("x-signature-version") ||
      "2";
    const changeReason =
      getHeader("X-Change-Reason") || getHeader("x-change-reason") || null;

    if (version !== "2" && version !== "v2") {
      console.error(
        `[MSW Mock Gateway] Obsolete signature version: "${version}"`
      );
      return {
        valid: false,
        status: 401,
        body: {
          detail:
            "Missing or obsolete signature format. Version 2 signature is required.",
        },
        strippedPath,
      };
    }

    const isValidSig = await verifyGatewaySignature(
      gatewaySig,
      userId,
      rolesStr,
      timestamp,
      version,
      changeReason,
      secret
    );

    if (!isValidSig) {
      console.error(
        `[MSW Mock Gateway] Invalid or tampered X-Gateway-Signature header: "${gatewaySig}"`
      );
      return {
        valid: false,
        status: 401,
        body: { detail: "Invalid gateway signature" },
        strippedPath,
      };
    }
  }

  return {
    valid: true,
    status: 200,
    body: { status: "ok" },
    strippedPath,
  };
}

const GATEWAY_API_PREFIXES = [
  "/api/",
  "/designer/",
  "/execution/",
  "/etmf/",
  "/interop/",
  "/ctms/",
  "/notifications/",
  "/quality/",
  "/safety/",
  "/tickets/",
  "/eisf/",
  "/org/",
  "/econsent/",
  "/terminology/",
  "/invalid-prefix/",
];

/**
 * Whether a request URL targets the API gateway (port 8000) or a service path,
 * so the mock service worker should intercept it instead of passing it through.
 * @param {URL} url
 * @returns {boolean}
 */
export function isGatewayApiCall(url) {
  return (
    url.port === "8000" ||
    GATEWAY_API_PREFIXES.some((prefix) => url.pathname.startsWith(prefix))
  );
}

/**
 * Normalizes a Vite BASE_URL into a leading-and-trailing-slash Service Worker scope.
 * @param {string|undefined} baseUrl
 * @param {string} [fallback="/"]
 * @returns {string}
 */
export function normalizeMswBasePath(baseUrl, fallback = "/") {
  const raw =
    typeof baseUrl === "string" && baseUrl.trim() ? baseUrl : fallback;
  const withLeading = raw.startsWith("/") ? raw : `/${raw}`;
  return withLeading.endsWith("/") ? withLeading : `${withLeading}/`;
}

/**
 * Resolves base-aware MSW `serviceWorker` registration options (`url` and `{ scope }`).
 * @param {string|undefined} baseUrl
 * @param {{ workerScript?: string, fallbackBase?: string }|string} [config]
 * @returns {{ url: string, options: { scope: string } }}
 */
export function resolveMswServiceWorkerOptions(baseUrl, config = {}) {
  const resolvedConfig =
    typeof config === "string" ? { workerScript: config } : config || {};
  const fallbackBase = resolvedConfig.fallbackBase || "/";
  const rawScript = resolvedConfig.workerScript || "mockServiceWorker.js";
  const cleanScript = rawScript.replace(/^\/+/, "");
  const scope = normalizeMswBasePath(baseUrl, fallbackBase);
  return {
    url: `${scope}${cleanScript}`,
    options: { scope },
  };
}

/**
 * Waits until the active Service Worker controls the page (or ready/timeout).
 * @param {number} [timeoutMs=1500]
 */
export async function waitForMswController(timeoutMs = 1500) {
  if (
    typeof navigator === "undefined" ||
    !("serviceWorker" in navigator) ||
    navigator.serviceWorker.controller
  ) {
    return;
  }
  await Promise.race([
    new Promise((resolve) => {
      navigator.serviceWorker.addEventListener("controllerchange", resolve, {
        once: true,
      });
    }),
    navigator.serviceWorker.ready,
    new Promise((resolve) => setTimeout(resolve, timeoutMs)),
  ]);
}

/**
 * Waits specifically for `navigator.serviceWorker.controller` attachment (`controllerchange` or timeout)
 * when `navigator.serviceWorker.ready` resolved before the active worker claimed control of the client.
 * @param {number} [timeoutMs=1500]
 */
export async function ensureServiceWorkerController(timeoutMs = 1500) {
  if (
    typeof navigator === "undefined" ||
    !("serviceWorker" in navigator) ||
    typeof navigator.serviceWorker?.addEventListener !== "function" ||
    navigator.serviceWorker.controller
  ) {
    return;
  }
  await new Promise((resolve) => {
    let timer = null;
    const done = () => {
      if (timer !== null) {
        clearTimeout(timer);
      }
      navigator.serviceWorker?.removeEventListener?.("controllerchange", done);
      resolve();
    };
    navigator.serviceWorker.addEventListener("controllerchange", done, {
      once: true,
    });
    if (navigator.serviceWorker.controller) {
      done();
      return;
    }
    timer = setTimeout(done, timeoutMs);
  });
}

/**
 * Creates a memoized MSW browser worker `startMswWorker` function without importing `msw` in `ui`.
 * @param {{
 *   getWorker?: () => { start: (options: Record<string, any>) => Promise<any> } | null | undefined,
 *   resolveServiceWorkerOptions?: (baseUrl?: string) => { url: string, options: { scope: string } },
 *   isDemoBuild?: (env?: Record<string, any>) => boolean,
 *   beforeStart?: (customOptions: Record<string, any>) => any,
 *   startedLogMessage?: string,
 *   warningLogPrefix?: string,
 *   controllerTimeoutMs?: number,
 * }} [config]
 */
export function createMswWorkerStarter(config = {}) {
  const {
    getWorker = () => null,
    resolveServiceWorkerOptions = (baseUrl) =>
      resolveMswServiceWorkerOptions(baseUrl),
    isDemoBuild = (env) =>
      env?.MODE === "demo" || env?.VITE_DEMO_MODE === "true",
    beforeStart,
    startedLogMessage = "[MSW] Mock Service Worker started.",
    warningLogPrefix = "[MSW] Service worker startup warning:",
    controllerTimeoutMs = 1500,
  } = config;

  let startPromise = null;

  return async function startMswWorker(customOptions = {}) {
    if (typeof beforeStart === "function") {
      const shortcut = await beforeStart(customOptions);
      if (shortcut !== undefined) {
        return shortcut;
      }
    }

    const activeWorker = customOptions.worker ?? getWorker();
    if (typeof window === "undefined" || !activeWorker) {
      return null;
    }
    if (startPromise && !customOptions.worker) {
      return startPromise;
    }

    const serviceWorker = resolveServiceWorkerOptions(customOptions.baseUrl);
    const onUnhandledFrame = isDemoBuild(customOptions.env) ? "error" : "warn";

    const runStart = async () => {
      try {
        const registration = await activeWorker.start({
          onUnhandledFrame,
          quiet: Boolean(customOptions.quiet),
          serviceWorker,
        });
        await waitForMswController(controllerTimeoutMs);
        await ensureServiceWorkerController(controllerTimeoutMs);
        if (startedLogMessage) {
          console.log(startedLogMessage);
        }
        return registration;
      } catch (err) {
        if (!customOptions.worker) {
          startPromise = null;
        }
        const resolvedEnv = customOptions.env ?? import.meta.env;
        if (resolvedEnv?.MODE !== "test") {
          console.warn(warningLogPrefix, err);
        }
        return null;
      }
    };

    if (customOptions.worker) {
      return runStart();
    }
    startPromise = runStart();
    return startPromise;
  };
}

/**
 * Evaluates a request BEFORE route-specific MSW handlers run so fail-closed
 * gateway checks (prefix validation, Subject-role blocking, X-Sig-Token on all
 * signed endpoints, X-Gateway-Signature verification, and demo off-origin guard)
 * cannot be bypassed by specific route handlers.
 *
 * Returns `{ blocked: false }` when the request is valid and should continue to
 * specific route handlers.
 *
 * @param {Request} request
 * @param {{ demoActive?: boolean, appLabel?: string, secret?: string }} [options]
 */
export async function evaluatePreHandlerGatewayBoundary(request, options = {}) {
  const url = new URL(request.url);
  const demoActive = Boolean(options.demoActive);
  const appLabel = options.appLabel || "demo";

  if (!isGatewayApiCall(url)) {
    const offOrigin =
      typeof globalThis.location?.origin === "string" &&
      globalThis.location.origin.startsWith("http")
        ? url.origin !== globalThis.location.origin
        : url.port === "8000" || url.port === "8080";

    if (demoActive && offOrigin) {
      return {
        blocked: true,
        status: 503,
        body: {
          title: "Off-origin request blocked in demo mode",
          status: 503,
          error: "DEMO_OFF_ORIGIN_BLOCKED",
          detail: `Isolated ${appLabel} build blocked external/off-origin request to ${url.origin}${url.pathname}.`,
        },
        headers: { "Content-Type": "application/json" },
      };
    }
    return { blocked: false };
  }

  const validation = await validateGatewayRequest(request, options);
  if (!validation.valid) {
    return {
      blocked: true,
      status: validation.status,
      body: validation.body,
      headers: { "Content-Type": "application/json" },
    };
  }

  return { blocked: false };
}

/**
 * Evaluates an unhandled request at the MSW catch-all boundary.
 * Fails closed with 501/503 in isolated demo builds while preserving passthrough in live dev/test modes.
 * @param {Request} request
 * @param {{ demoActive?: boolean, appLabel?: string }} [options]
 */
export async function evaluateDemoBoundaryRequest(request, options = {}) {
  const url = new URL(request.url);
  const demoActive = Boolean(options.demoActive);
  const appLabel = options.appLabel || "demo";

  if (!isGatewayApiCall(url)) {
    const offOrigin =
      typeof globalThis.location?.origin === "string" &&
      globalThis.location.origin.startsWith("http")
        ? url.origin !== globalThis.location.origin
        : url.port === "8000" || url.port === "8080";

    if (demoActive && offOrigin) {
      return {
        passthrough: false,
        status: 503,
        body: {
          title: "Off-origin request blocked in demo mode",
          status: 503,
          error: "DEMO_OFF_ORIGIN_BLOCKED",
          detail: `Isolated ${appLabel} build blocked external/off-origin request to ${url.origin}${url.pathname}.`,
        },
      };
    }
    return { passthrough: true };
  }

  const validation = await validateGatewayRequest(request);
  if (!validation.valid) {
    return {
      passthrough: false,
      status: validation.status,
      body: validation.body,
      headers: { "Content-Type": "application/json" },
    };
  }

  if (demoActive) {
    return {
      passthrough: false,
      status: 501,
      body: {
        title: "Demo endpoint not mocked",
        status: 501,
        error: "DEMO_UNMOCKED_ENDPOINT",
        detail: `No synthetic ${appLabel} handler registered for ${request.method} ${url.pathname}.`,
      },
    };
  }

  return { passthrough: true };
}
