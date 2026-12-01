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
 * Checks if a route path is signature-gated.
 *
 * @param {string} pathLower - Lowercase HTTP route path.
 * @returns {boolean} True if signature-gated.
 */
export function isPathSignatureGated(pathLower) {
  if (!pathLower) return false;
  if (pathLower.includes("capture-consent")) return true;
  if (pathLower.includes("econsent")) return false; // eConsent handles internal subject consent

  for (const pattern of SIGNATURE_GATED_PATTERNS) {
    if (pattern === "sign") {
      const segments = pathLower.split("/");
      if (segments.includes("sign") || pathLower.endsWith("/sign")) {
        return true;
      }
    } else if (pathLower.includes(pattern)) {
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
  const isMutation = ["POST", "PUT", "DELETE", "PATCH"].includes(methodUpper);
  const isGated = isPathSignatureGated(pathLower);

  if (isMutation && isGated) {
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
 * so the in-process mock fetch router intercepts it instead of passing it through.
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
 * Normalizes a Vite BASE_URL into a leading-and-trailing-slash base path.
 * @param {string|undefined} baseUrl
 * @param {string} [fallback="/"]
 * @returns {string}
 */
export function normalizeMockBasePath(baseUrl, fallback = "/") {
  const raw =
    typeof baseUrl === "string" && baseUrl.trim() ? baseUrl : fallback;
  const withLeading = raw.startsWith("/") ? raw : `/${raw}`;
  return withLeading.endsWith("/") ? withLeading : `${withLeading}/`;
}

export const normalizeMswBasePath = normalizeMockBasePath;

const PASSTHROUGH_SYMBOL = Symbol.for("cadence.mockGateway.passthrough");
const MOCK_ROUTER_CONTROLLER_SYMBOL = Symbol.for(
  "cadence.mockGateway.routerController"
);
const COMPILED_ROUTE_CACHE = new Map();
let mockRequestSequence = 0;

function nextMockRequestId() {
  mockRequestSequence += 1;
  return `mock-req-${mockRequestSequence}`;
}

function safeDecodeSegment(segment) {
  try {
    return decodeURIComponent(segment);
  } catch {
    return segment;
  }
}

function compileMockRoutePattern(pattern) {
  const rawPattern = String(pattern || "*");
  const cached = COMPILED_ROUTE_CACHE.get(rawPattern);
  if (cached) {
    return cached;
  }

  const cleanPattern = rawPattern.split("?")[0];
  if (cleanPattern === "*") {
    const catchAll = {
      matchFullUrl: true,
      isCatchAll: true,
      regex: null,
      paramNames: [],
    };
    COMPILED_ROUTE_CACHE.set(rawPattern, catchAll);
    return catchAll;
  }

  const matchFullUrl =
    cleanPattern.startsWith("http://") ||
    cleanPattern.startsWith("https://") ||
    cleanPattern.startsWith("*");

  const paramNames = [];
  let regexSource = "^";
  let idx = 0;

  while (idx < cleanPattern.length) {
    const ch = cleanPattern[idx];
    if (ch === "*") {
      regexSource += "(?:.*)";
      idx += 1;
      continue;
    }

    if (ch === ":") {
      const rest = cleanPattern.slice(idx + 1);
      const paramMatch = /^([A-Za-z_][A-Za-z0-9_]*)/.exec(rest);
      if (paramMatch) {
        paramNames.push(paramMatch[1]);
        regexSource += "([^/]+)";
        idx += 1 + paramMatch[1].length;
        continue;
      }
    }

    if ("\\^$.|+?()[]{}".includes(ch)) {
      regexSource += `\\${ch}`;
    } else {
      regexSource += ch;
    }
    idx += 1;
  }

  regexSource += "$";
  const compiled = {
    matchFullUrl,
    isCatchAll: false,
    regex: new RegExp(regexSource),
    paramNames,
  };
  COMPILED_ROUTE_CACHE.set(rawPattern, compiled);
  return compiled;
}

/**
 * Matches a request URL against an `http.*` route pattern (`*`, prefix/suffix `*`, and `:param` segments).
 * Returns decoded `params` on match or `null` when unmatched.
 * @param {string} pattern
 * @param {string|URL} requestUrl
 * @returns {Record<string, string>|null}
 */
export function matchMockRoutePattern(pattern, requestUrl) {
  const compiled = compileMockRoutePattern(pattern);
  if (compiled.isCatchAll) {
    return {};
  }

  const parsed =
    requestUrl instanceof URL
      ? requestUrl
      : new URL(String(requestUrl), "http://localhost");
  const candidate = compiled.matchFullUrl
    ? `${parsed.origin}${parsed.pathname}`
    : parsed.pathname;

  const match = compiled.regex.exec(candidate);
  if (!match) {
    return null;
  }

  const params = {};
  for (let i = 0; i < compiled.paramNames.length; i += 1) {
    params[compiled.paramNames[i]] = safeDecodeSegment(match[i + 1] ?? "");
  }
  return params;
}

/**
 * Zero-dependency `Response` subclass with static serialization helpers for mock handlers.
 */
export class HttpResponse extends Response {
  constructor(body = null, init = undefined) {
    super(body ?? null, init);
  }

  static json(body, init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "application/json");
    }
    const serialized = JSON.stringify(body === undefined ? null : body);
    return new HttpResponse(serialized, { ...init, headers });
  }

  static text(body, init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "text/plain;charset=UTF-8");
    }
    return new HttpResponse(body == null ? "" : String(body), {
      ...init,
      headers,
    });
  }

  static html(body, init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "text/html;charset=UTF-8");
    }
    return new HttpResponse(body == null ? "" : String(body), {
      ...init,
      headers,
    });
  }

  static arrayBuffer(body, init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "application/octet-stream");
    }
    return new HttpResponse(body, { ...init, headers });
  }

  static error() {
    return Response.error();
  }
}

/**
 * Signals that the matched mock handler intentionally delegates the request to the underlying `fetch`.
 * @returns {Response}
 */
export function passthrough() {
  const response = new HttpResponse(null, {
    status: 302,
    statusText: "Passthrough",
    headers: {
      "x-msw-intention": "passthrough",
    },
  });
  Object.defineProperty(response, PASSTHROUGH_SYMBOL, {
    value: true,
    enumerable: false,
  });
  return response;
}

/**
 * Returns `true` when `response` was produced by `passthrough()`.
 * @param {Response|null|undefined} response
 * @returns {boolean}
 */
export function isPassthroughResponse(response) {
  return Boolean(
    response &&
    (response[PASSTHROUGH_SYMBOL] === true ||
      response.headers?.get?.("x-msw-intention") === "passthrough")
  );
}

/**
 * @typedef {{
 *   request: Request,
 *   params: Record<string, string>,
 *   requestId: string,
 * }} MockResolverContext
 */

/**
 * @typedef {(ctx: MockResolverContext) => Promise<Response|void|null|undefined>|Response|void|null|undefined} MockRouteResolver
 */

/**
 * @typedef {{
 *   info: { header: string, method: string, path: string },
 *   method: string,
 *   pattern: string,
 *   resolver: MockRouteResolver,
 *   run: (ctx: { request: Request, requestId?: string }) => Promise<{ response: Response, params: Record<string, string> }|null>,
 * }} MockHttpHandler
 */

/**
 * @param {string} method
 * @param {string} pattern
 * @param {MockRouteResolver} resolver
 * @returns {MockHttpHandler}
 */
function createHttpHandler(method, pattern, resolver) {
  const normalizedMethod = String(method || "ALL").toUpperCase();
  const routePattern = String(pattern || "*");

  return {
    info: {
      header: `${normalizedMethod} ${routePattern}`,
      method: normalizedMethod,
      path: routePattern,
    },
    method: normalizedMethod,
    pattern: routePattern,
    resolver,
    async run({ request, requestId } = {}) {
      if (!request) {
        return null;
      }
      const reqMethod = String(request.method || "GET").toUpperCase();
      if (normalizedMethod !== "ALL" && reqMethod !== normalizedMethod) {
        return null;
      }
      const params = matchMockRoutePattern(routePattern, request.url);
      if (!params) {
        return null;
      }
      const resolved = await resolver({
        request,
        params,
        requestId: requestId || nextMockRequestId(),
      });
      if (resolved === undefined || resolved === null) {
        return null;
      }
      return {
        response: resolved,
        params,
      };
    },
  };
}

export const http = Object.freeze({
  all: (pattern, resolver) => createHttpHandler("ALL", pattern, resolver),
  get: (pattern, resolver) => createHttpHandler("GET", pattern, resolver),
  post: (pattern, resolver) => createHttpHandler("POST", pattern, resolver),
  put: (pattern, resolver) => createHttpHandler("PUT", pattern, resolver),
  patch: (pattern, resolver) => createHttpHandler("PATCH", pattern, resolver),
  delete: (pattern, resolver) => createHttpHandler("DELETE", pattern, resolver),
  head: (pattern, resolver) => createHttpHandler("HEAD", pattern, resolver),
  options: (pattern, resolver) =>
    createHttpHandler("OPTIONS", pattern, resolver),
});

/**
 * Evaluates `request` sequentially against `handlers`, returning the first `Response`
 * or `undefined` when no handler matches (or matched handlers return `undefined` to fall through).
 * @param {Array<{ run: (ctx: { request: Request, requestId?: string }) => Promise<{ response?: Response }|null> }>} handlers
 * @param {Request} request
 * @returns {Promise<Response|undefined>}
 */
export async function getResponse(handlers, request) {
  const requestId = nextMockRequestId();
  for (const handler of handlers || []) {
    if (!handler || typeof handler.run !== "function") {
      continue;
    }
    const result = await handler.run({ request, requestId });
    if (result?.response) {
      return result.response;
    }
  }
  return undefined;
}

function resolveRuntimeOriginBase(baseUrl, target) {
  if (
    typeof baseUrl === "string" &&
    (baseUrl.startsWith("http://") || baseUrl.startsWith("https://"))
  ) {
    return baseUrl;
  }
  const targetHref = target?.location?.href;
  if (
    typeof targetHref === "string" &&
    (targetHref.startsWith("http://") || targetHref.startsWith("https://"))
  ) {
    return targetHref;
  }
  const globalHref = globalThis.location?.href;
  if (
    typeof globalHref === "string" &&
    (globalHref.startsWith("http://") || globalHref.startsWith("https://"))
  ) {
    return globalHref;
  }
  return "http://localhost/";
}

function buildInterceptedRequest(input, init, fallbackBase) {
  if (input instanceof Request) {
    return init === undefined ? input.clone() : new Request(input, init);
  }
  const resolvedHref =
    input instanceof URL
      ? input.href
      : new URL(String(input), fallbackBase).href;
  return new Request(resolvedHref, init);
}

function attachResponseUrl(response, requestUrl) {
  if (response && !response.url) {
    try {
      Object.defineProperty(response, "url", {
        value: requestUrl,
        configurable: true,
      });
    } catch {
      // Ignore immutable Response implementations.
    }
  }
  return response;
}

function throwIfAborted(signal) {
  if (!signal?.aborted) {
    return;
  }
  if (signal.reason !== undefined) {
    throw signal.reason;
  }
  const abortError = new Error("The operation was aborted.");
  abortError.name = "AbortError";
  throw abortError;
}

function createMockFetchDispatcher({
  resolveHandlers,
  resolveUnhandledStrategy,
  getUnderlyingFetch,
  target,
  baseUrl,
  prepareRequest,
}) {
  return async function mockRouterFetch(input, init) {
    const fallbackBase = resolveRuntimeOriginBase(baseUrl, target);
    let request = buildInterceptedRequest(input, init, fallbackBase);
    throwIfAborted(request.signal);

    if (typeof prepareRequest === "function") {
      const maybeReplaced = await prepareRequest({
        request,
        url: new URL(request.url),
        headers: request.headers,
        target,
      });
      if (maybeReplaced instanceof Request) {
        request = maybeReplaced;
      }
    }

    const activeHandlers = resolveHandlers();
    const matchedResponse = await getResponse(activeHandlers, request);
    throwIfAborted(request.signal);

    if (matchedResponse && !isPassthroughResponse(matchedResponse)) {
      return attachResponseUrl(matchedResponse, request.url);
    }

    const underlyingFetch = getUnderlyingFetch();
    if (!matchedResponse) {
      const strategyOption = resolveUnhandledStrategy();
      const strategy =
        typeof strategyOption === "function"
          ? strategyOption(request)
          : strategyOption || "bypass";

      if (strategy === "error") {
        throw new Error(
          `[MockFetchRouter] Unhandled ${request.method} ${request.url} (onUnhandledRequest: "error").`
        );
      }
      if (strategy === "warn") {
        console.warn(
          `[MockFetchRouter] Unhandled ${request.method} ${request.url}`
        );
      }
    }

    if (typeof underlyingFetch !== "function") {
      throw new TypeError(
        `[MockFetchRouter] Underlying fetch is unavailable for passthrough request ${request.method} ${request.url}.`
      );
    }
    return underlyingFetch(input, init);
  };
}

/**
 * Installs an idempotent in-process `fetch` router on `target` (defaults to `globalThis`).
 * @param {{
 *   handlers?: Array<any>,
 *   getHandlers?: () => Array<any>,
 *   target?: typeof globalThis,
 *   baseUrl?: string,
 *   prepareRequest?: (ctx: { request: Request, url: URL, headers: Headers, target: any }) => Promise<Request|void>|Request|void,
 *   onUnhandledRequest?: "bypass"|"warn"|"error"|((request: Request) => "bypass"|"warn"|"error"|void),
 *   startedLogMessage?: string,
 *   quiet?: boolean,
 * }} [options]
 */
export async function installMockFetchRouter(options = {}) {
  const {
    handlers = [],
    getHandlers,
    target = globalThis,
    baseUrl,
    prepareRequest,
    onUnhandledRequest = "bypass",
    startedLogMessage = "",
    quiet = false,
  } = options;

  if (!target || typeof target.fetch !== "function") {
    return null;
  }

  const existingController = target.fetch[MOCK_ROUTER_CONTROLLER_SYMBOL];
  if (existingController) {
    return existingController;
  }

  const previousFetch = target.fetch.bind(target);
  const rawPreviousFetch = target.fetch;
  const resolveHandlers =
    typeof getHandlers === "function" ? getHandlers : () => handlers;

  const routerFetch = createMockFetchDispatcher({
    resolveHandlers,
    resolveUnhandledStrategy: () => onUnhandledRequest,
    getUnderlyingFetch: () => previousFetch,
    target,
    baseUrl,
    prepareRequest,
  });

  const controller = {
    active: true,
    target,
    stop() {
      if (!controller.active) {
        return;
      }
      controller.active = false;
      if (target.fetch === routerFetch) {
        target.fetch = rawPreviousFetch;
      }
      if (
        typeof window !== "undefined" &&
        target === globalThis &&
        window.fetch === routerFetch
      ) {
        window.fetch = rawPreviousFetch;
      }
    },
  };

  Object.defineProperty(routerFetch, MOCK_ROUTER_CONTROLLER_SYMBOL, {
    value: controller,
    enumerable: false,
  });

  target.fetch = routerFetch;
  if (typeof window !== "undefined" && target === globalThis) {
    window.fetch = routerFetch;
  }

  if (!quiet && startedLogMessage) {
    console.log(startedLogMessage);
  }

  return controller;
}

/**
 * Creates a lightweight Vitest/Node/jsdom mock server wrapping `globalThis.fetch` without Service Workers or `@mswjs/interceptors`.
 * @param {...any} initialHandlers
 */
export function setupMockServer(...initialHandlers) {
  let baseHandlers = [...initialHandlers];
  let runtimeHandlers = [];
  let listening = false;
  let unhandledStrategy = "bypass";
  let savedGlobalFetch = null;
  let savedBoundFetch = null;
  let savedWindowFetch = null;
  let installedFetch = null;

  const listHandlers = () => [...runtimeHandlers, ...baseHandlers];

  return {
    listen(options = {}) {
      unhandledStrategy = options?.onUnhandledRequest || "bypass";
      if (listening) {
        return;
      }
      savedGlobalFetch = globalThis.fetch;
      savedBoundFetch =
        typeof savedGlobalFetch === "function"
          ? savedGlobalFetch.bind(globalThis)
          : null;
      savedWindowFetch =
        typeof window !== "undefined" ? window.fetch : undefined;

      installedFetch = createMockFetchDispatcher({
        resolveHandlers: listHandlers,
        resolveUnhandledStrategy: () => unhandledStrategy,
        getUnderlyingFetch: () => savedBoundFetch,
        target: globalThis,
      });

      globalThis.fetch = installedFetch;
      if (typeof window !== "undefined") {
        window.fetch = installedFetch;
      }
      listening = true;
    },

    use(...extraHandlers) {
      runtimeHandlers = [...extraHandlers, ...runtimeHandlers];
    },

    resetHandlers(...nextHandlers) {
      runtimeHandlers = [];
      if (nextHandlers.length > 0) {
        baseHandlers = [...nextHandlers];
      }
    },

    restoreHandlers() {
      // Stateless handlers need no one-shot restoration; included for test harness parity.
    },

    listHandlers,

    close() {
      runtimeHandlers = [];
      if (!listening) {
        return;
      }
      if (globalThis.fetch === installedFetch || savedGlobalFetch) {
        globalThis.fetch = savedGlobalFetch;
      }
      if (typeof window !== "undefined" && savedWindowFetch !== undefined) {
        window.fetch = savedWindowFetch;
      }
      savedGlobalFetch = null;
      savedBoundFetch = null;
      savedWindowFetch = null;
      installedFetch = null;
      listening = false;
    },
  };
}

/**
 * Evaluates an unhandled request at the demo gateway catch-all boundary.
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
