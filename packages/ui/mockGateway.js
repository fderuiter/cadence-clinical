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
 * so the mock gateway router should intercept it instead of passing it through.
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
export function normalizeMswBasePath(baseUrl, fallback = "/") {
  const raw =
    typeof baseUrl === "string" && baseUrl.trim() ? baseUrl : fallback;
  const withLeading = raw.startsWith("/") ? raw : `/${raw}`;
  return withLeading.endsWith("/") ? withLeading : `${withLeading}/`;
}

export const normalizeMockBasePath = normalizeMswBasePath;

const PASSTHROUGH_SYMBOL = Symbol.for("cadence.mockGateway.passthrough");
const NULL_BODY_STATUSES = new Set([101, 204, 205, 304]);

/**
 * Zero-dependency Fetch Response helper compatible with `new HttpResponse(body, init)`
 * and `HttpResponse.json(data, init)`.
 */
export class HttpResponse extends Response {
  /**
   * @param {BodyInit | null} [body]
   * @param {ResponseInit} [init]
   */
  constructor(body = null, init = undefined) {
    super(body, init);
  }

  /**
   * @param {any} data
   * @param {ResponseInit} [init]
   * @returns {HttpResponse}
   */
  static json(data, init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "application/json");
    }
    const status = init?.status ?? 200;
    const body = NULL_BODY_STATUSES.has(status)
      ? null
      : data === undefined
        ? "null"
        : JSON.stringify(data);
    return new HttpResponse(body, { ...init, headers });
  }

  /**
   * @param {string | null} [body]
   * @param {ResponseInit} [init]
   * @returns {HttpResponse}
   */
  static text(body = "", init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "text/plain;charset=UTF-8");
    }
    return new HttpResponse(body ?? "", { ...init, headers });
  }

  /**
   * @param {ArrayBuffer | ArrayBufferView} [body]
   * @param {ResponseInit} [init]
   * @returns {HttpResponse}
   */
  static arrayBuffer(body = new ArrayBuffer(0), init = undefined) {
    const headers = new Headers(init?.headers);
    if (!headers.has("Content-Type")) {
      headers.set("Content-Type", "application/octet-stream");
    }
    if (!headers.has("Content-Length")) {
      headers.set("Content-Length", String(body ? body.byteLength : 0));
    }
    return new HttpResponse(/** @type {BodyInit} */ (body), {
      ...init,
      headers,
    });
  }

  /**
   * @returns {Response}
   */
  static error() {
    return Response.error();
  }
}

/**
 * Signals that an intercepted request should bypass mock handlers and delegate
 * to the underlying fetch transport.
 * @returns {HttpResponse}
 */
export function passthrough() {
  const response = new HttpResponse(null, {
    status: 200,
    headers: { "x-msw-intention": "passthrough" },
  });
  Object.defineProperty(response, PASSTHROUGH_SYMBOL, {
    value: true,
    enumerable: false,
  });
  return response;
}

/**
 * Checks whether a Response was produced by `passthrough()`.
 * @param {Response | null | undefined} response
 * @returns {boolean}
 */
export function isPassthroughResponse(response) {
  if (!response || typeof response !== "object") {
    return false;
  }
  if (/** @type {any} */ (response)[PASSTHROUGH_SYMBOL]) {
    return true;
  }
  return (
    typeof response.headers?.get === "function" &&
    response.headers.get("x-msw-intention") === "passthrough"
  );
}

/**
 * @typedef {Record<string, string>} MockRouteParams
 * @typedef {{ request: Request, params: MockRouteParams }} MockResolverContext
 * @typedef {(context: MockResolverContext) => Response | undefined | null | void | Promise<Response | undefined | null | void>} MockRouteResolver
 * @typedef {{
 *   info: { method: string, header: string, path: string | RegExp },
 *   match: (request: Request, baseUrl?: string) => MockRouteParams | null,
 *   run: (input: { request: Request, baseUrl?: string }) => Promise<{ response: Response, params: MockRouteParams } | null>,
 * }} MockRequestHandler
 * @typedef {{
 *   onUnhandledRequest?: "bypass" | "warn" | "error",
 *   onUnhandledFrame?: "bypass" | "warn" | "error",
 *   quiet?: boolean,
 *   baseUrl?: string,
 * }} MockListenOptions
 * @typedef {{
 *   listen: (options?: MockListenOptions) => void,
 *   use: (...handlers: MockRequestHandler[]) => void,
 *   resetHandlers: (...nextHandlers: MockRequestHandler[]) => void,
 *   close: () => void,
 * }} MockServer
 */

/**
 * @param {string} value
 * @returns {string}
 */
function safeDecodeParam(value) {
  try {
    return decodeURIComponent(value);
  } catch {
    return value;
  }
}

/**
 * @param {string} raw
 * @returns {string}
 */
function escapeRegexChar(raw) {
  return raw.replace(/[.+?^${}()|[\]\\]/g, "\\$&");
}

/**
 * Compiles a path/URL segment pattern (`*` wildcards and `:param` tokens) into a RegExp and ordered param names.
 * @param {string} patternBody
 * @returns {{ regex: RegExp, paramNames: string[] }}
 */
function compileSegmentPattern(patternBody) {
  /** @type {string[]} */
  const paramNames = [];
  let source = "^";
  let i = 0;

  while (i < patternBody.length) {
    const ch = patternBody[i];
    if (ch === "*") {
      source += "(?:.*)";
      i += 1;
      continue;
    }
    if (
      ch === ":" &&
      (i === 0 || patternBody[i - 1] === "/") &&
      /[A-Za-z_]/.test(patternBody[i + 1] || "")
    ) {
      let end = i + 2;
      while (
        end < patternBody.length &&
        /[A-Za-z0-9_]/.test(patternBody[end])
      ) {
        end += 1;
      }
      paramNames.push(patternBody.slice(i + 1, end));
      source += "([^/]+)";
      i = end;
      continue;
    }
    source += escapeRegexChar(ch);
    i += 1;
  }

  if (!patternBody.endsWith("*") && !patternBody.endsWith("/")) {
    source += "\\/?";
  }
  source += "$";

  return { regex: new RegExp(source), paramNames };
}

/**
 * @param {string | undefined} baseUrl
 * @returns {string}
 */
function resolveDefaultOrigin(baseUrl) {
  if (typeof baseUrl === "string" && /^https?:\/\//i.test(baseUrl)) {
    try {
      return new URL(baseUrl).origin;
    } catch {
      // fall through
    }
  }
  if (
    typeof globalThis.location?.origin === "string" &&
    globalThis.location.origin.startsWith("http")
  ) {
    return globalThis.location.origin;
  }
  return "http://localhost";
}

/**
 * @param {string | RegExp} pattern
 * @returns {(url: URL) => MockRouteParams | null}
 */
function createUrlMatcher(pattern) {
  if (pattern instanceof RegExp) {
    return (url) => {
      const fullTarget = `${url.origin}${url.pathname}`;
      if (pattern.test(fullTarget) || pattern.test(url.pathname)) {
        return {};
      }
      return null;
    };
  }

  const normalizedPattern = String(pattern);
  if (normalizedPattern === "*") {
    return () => ({});
  }

  const extractParams = (compiled, candidate) => {
    const m = compiled.regex.exec(candidate);
    if (!m) return null;
    /** @type {MockRouteParams} */
    const params = {};
    for (let idx = 0; idx < compiled.paramNames.length; idx += 1) {
      params[compiled.paramNames[idx]] = safeDecodeParam(m[idx + 1] ?? "");
    }
    return params;
  };

  if (normalizedPattern.startsWith("*/")) {
    const compiled = compileSegmentPattern(normalizedPattern.slice(2));
    return (url) => {
      const rawPath = url.pathname.replace(/^\/+/, "");
      const direct = extractParams(compiled, rawPath);
      if (direct) return direct;

      const stripped = stripGatewayPathPrefix(rawPath);
      if (stripped !== rawPath) {
        const fromStripped = extractParams(compiled, stripped);
        if (fromStripped) return fromStripped;
      }

      const apiIdx = rawPath.indexOf("/api/");
      if (apiIdx > 0) {
        const fromSubpathApi = extractParams(
          compiled,
          rawPath.slice(apiIdx + 1)
        );
        if (fromSubpathApi) return fromSubpathApi;
      }
      return null;
    };
  }

  if (normalizedPattern.startsWith("/")) {
    const compiled = compileSegmentPattern(normalizedPattern);
    return (url) => extractParams(compiled, url.pathname);
  }

  const compiledFull = compileSegmentPattern(normalizedPattern);
  return (url) => extractParams(compiledFull, `${url.origin}${url.pathname}`);
}

/**
 * @param {string} expectedMethod
 * @param {string | RegExp} pathPattern
 * @param {MockRouteResolver} resolver
 * @returns {MockRequestHandler}
 */
function createHttpHandler(expectedMethod, pathPattern, resolver) {
  const methodUpper = expectedMethod.toUpperCase();
  const matchUrl = createUrlMatcher(pathPattern);

  /**
   * @param {Request} request
   * @param {string} [baseUrl]
   * @returns {MockRouteParams | null}
   */
  function match(request, baseUrl) {
    const reqMethod = String(request?.method || "GET").toUpperCase();
    if (methodUpper !== "ALL" && reqMethod !== methodUpper) {
      return null;
    }
    const origin = resolveDefaultOrigin(baseUrl);
    let parsedUrl;
    try {
      parsedUrl = new URL(String(request.url), origin);
    } catch {
      return null;
    }
    return matchUrl(parsedUrl);
  }

  /**
   * @param {{ request: Request, baseUrl?: string }} input
   * @returns {Promise<{ response: Response, params: MockRouteParams } | null>}
   */
  async function run({ request, baseUrl }) {
    const params = match(request, baseUrl);
    if (!params) {
      return null;
    }
    const resolverRequest =
      typeof request?.clone === "function" ? request.clone() : request;
    const response = await resolver({ request: resolverRequest, params });
    if (!response) {
      return null;
    }
    return { response, params };
  }

  return {
    info: {
      method: methodUpper,
      header: `${methodUpper} ${String(pathPattern)}`,
      path: pathPattern,
    },
    match,
    run,
  };
}

export const http = {
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  all: (path, resolver) => createHttpHandler("ALL", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  get: (path, resolver) => createHttpHandler("GET", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  post: (path, resolver) => createHttpHandler("POST", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  put: (path, resolver) => createHttpHandler("PUT", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  patch: (path, resolver) => createHttpHandler("PATCH", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  delete: (path, resolver) => createHttpHandler("DELETE", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  head: (path, resolver) => createHttpHandler("HEAD", path, resolver),
  /** @param {string | RegExp} path @param {MockRouteResolver} resolver */
  options: (path, resolver) => createHttpHandler("OPTIONS", path, resolver),
};

/**
 * Evaluates a list of mock handlers sequentially against `request`, falling through
 * whenever a handler does not match or returns `undefined`.
 *
 * @param {ReadonlyArray<MockRequestHandler>} handlers
 * @param {Request} request
 * @param {{ baseUrl?: string }} [options]
 * @returns {Promise<Response | undefined>}
 */
export async function getResponse(handlers, request, options = {}) {
  if (!Array.isArray(handlers) || handlers.length === 0) {
    return undefined;
  }
  for (const handler of handlers) {
    if (!handler || typeof handler.run !== "function") {
      continue;
    }
    const result = await handler.run({
      request,
      baseUrl: options?.baseUrl,
    });
    if (result?.response) {
      return result.response;
    }
  }
  return undefined;
}

/**
 * Builds a normalized `Request` from `fetch(input, init)` arguments without consuming
 * `input`'s stream if `input` is a `Request` that may still pass through to native `fetch`.
 *
 * @param {RequestInfo | URL} input
 * @param {RequestInit | undefined} init
 * @param {string} baseHref
 * @returns {Promise<Request>}
 */
async function buildInterceptedRequest(input, init, baseHref) {
  const rawUrl = input instanceof Request ? input.url : String(input);
  const resolvedUrl = new URL(rawUrl, baseHref).href;

  if (input instanceof Request) {
    const method = String(init?.method || input.method || "GET").toUpperCase();
    const headers = new Headers(init?.headers || input.headers);
    const hasBody = method !== "GET" && method !== "HEAD";
    let body;
    if (init?.body !== undefined) {
      body = init.body;
    } else if (hasBody && input.body !== null) {
      const buf = await input.clone().arrayBuffer();
      body = buf.byteLength > 0 ? buf : undefined;
    }
    return new Request(resolvedUrl, {
      method,
      headers,
      body: body ?? undefined,
      signal: init?.signal || input.signal,
    });
  }

  return new Request(resolvedUrl, init);
}

/**
 * Resolves unhandled-request policy (`"bypass" | "warn" | "error"`).
 * @param {MockListenOptions | undefined} options
 * @param {"bypass" | "warn" | "error"} [fallback="bypass"]
 * @returns {"bypass" | "warn" | "error"}
 */
function resolveUnhandledPolicy(options, fallback = "bypass") {
  const raw = options?.onUnhandledRequest ?? options?.onUnhandledFrame;
  if (raw === "error" || raw === "warn" || raw === "bypass") {
    return raw;
  }
  return fallback;
}

/**
 * Installs an in-process `fetch` router on `target` (default `globalThis`).
 * When `target.fetch` is Cadence's `authorizedFetch` wrapper, attaches as the inner
 * network transport so bearer-token, RFC 8187 `X-Change-Reason`, and demo-persona
 * header injection in `authorization.js` run ahead of route matching.
 *
 * @param {{
 *   handlers?: MockRequestHandler[],
 *   target?: typeof globalThis,
 *   baseUrl?: string,
 *   onUnhandledRequest?: "bypass" | "warn" | "error",
 *   onUnhandledFrame?: "bypass" | "warn" | "error",
 * }} [config]
 */
export function installMockFetchRouter(config = {}) {
  const target = config.target ?? globalThis;
  let baseHandlers = Array.isArray(config.handlers) ? [...config.handlers] : [];
  /** @type {MockRequestHandler[]} */
  let runtimeHandlers = [];
  let unhandledPolicy = resolveUnhandledPolicy(config, "bypass");

  if (!target || typeof target.fetch !== "function") {
    return {
      uninstall() {},
      use(...extra) {
        runtimeHandlers = [...extra, ...runtimeHandlers];
      },
      resetHandlers(...next) {
        runtimeHandlers = [];
        if (next.length > 0) baseHandlers = [...next];
      },
    };
  }

  const currentFetch = /** @type {any} */ (target.fetch);
  if (currentFetch.__cadenceMockRouterController) {
    return currentFetch.__cadenceMockRouterController;
  }
  if (
    currentFetch.__cadenceAuthorized &&
    typeof currentFetch.__cadenceGetTransport === "function"
  ) {
    const existingTransport = currentFetch.__cadenceGetTransport();
    if (existingTransport?.__cadenceMockRouterController) {
      return existingTransport.__cadenceMockRouterController;
    }
  }

  const attachToAuthorizedTransport =
    Boolean(currentFetch.__cadenceAuthorized) &&
    typeof currentFetch.__cadenceGetTransport === "function" &&
    typeof currentFetch.__cadenceSetTransport === "function";

  const restoredFetch = attachToAuthorizedTransport
    ? currentFetch.__cadenceGetTransport()
    : currentFetch;

  const underlyingFetch = attachToAuthorizedTransport
    ? restoredFetch
    : (
        /** @type {RequestInfo | URL} */ reqInput,
        /** @type {RequestInit | undefined} */ reqInit
      ) => currentFetch.call(target, reqInput, reqInit);

  const routerFetch = async (
    /** @type {RequestInfo | URL} */ input,
    /** @type {RequestInit | undefined} */ init
  ) => {
    const baseHref =
      config.baseUrl ||
      target.location?.href ||
      (typeof globalThis.location?.href === "string"
        ? globalThis.location.href
        : "") ||
      "http://localhost/";

    const request = await buildInterceptedRequest(input, init, baseHref);
    const activeHandlers =
      runtimeHandlers.length > 0
        ? [...runtimeHandlers, ...baseHandlers]
        : baseHandlers;

    const mocked = await getResponse(activeHandlers, request, {
      baseUrl: config.baseUrl || target.location?.origin,
    });

    if (mocked && !isPassthroughResponse(mocked)) {
      return mocked;
    }

    if (!mocked) {
      const message = `[Mock Fetch Router] Unhandled ${request.method} ${request.url}`;
      if (unhandledPolicy === "error") {
        throw new Error(message);
      }
      if (unhandledPolicy === "warn") {
        console.warn(message);
      }
    }

    return underlyingFetch(input, init);
  };

  let installed = true;
  const controller = {
    /** @param {MockListenOptions} [nextOptions] */
    configure(nextOptions) {
      unhandledPolicy = resolveUnhandledPolicy(nextOptions, unhandledPolicy);
    },
    /** @param {...MockRequestHandler} extra */
    use(...extra) {
      runtimeHandlers = [...extra, ...runtimeHandlers];
    },
    /** @param {...MockRequestHandler} next */
    resetHandlers(...next) {
      runtimeHandlers = [];
      if (next.length > 0) {
        baseHandlers = [...next];
      }
    },
    uninstall() {
      if (!installed) return;
      installed = false;
      const latestFetch = /** @type {any} */ (target.fetch);
      if (attachToAuthorizedTransport && latestFetch === currentFetch) {
        currentFetch.__cadenceSetTransport(restoredFetch);
        return;
      }
      if (
        latestFetch?.__cadenceAuthorized &&
        typeof latestFetch.__cadenceGetTransport === "function" &&
        typeof latestFetch.__cadenceSetTransport === "function" &&
        latestFetch.__cadenceGetTransport() === routerFetch
      ) {
        latestFetch.__cadenceSetTransport(restoredFetch);
        return;
      }
      if (latestFetch === routerFetch) {
        target.fetch = restoredFetch;
      }
    },
  };

  Object.defineProperty(routerFetch, "__cadenceMockRouterController", {
    value: controller,
    enumerable: false,
  });

  if (attachToAuthorizedTransport) {
    currentFetch.__cadenceSetTransport(routerFetch);
  } else {
    target.fetch = /** @type {typeof fetch} */ (routerFetch);
  }

  return controller;
}

/**
 * Creates an in-process mock server (`listen`, `use`, `resetHandlers`, `close`)
 * for Vitest unit and integration suites.
 *
 * @param {...MockRequestHandler} initialHandlers
 * @returns {MockServer}
 */
export function setupMockServer(...initialHandlers) {
  let baseHandlers = [...initialHandlers];
  /** @type {MockRequestHandler[]} */
  let pendingRuntimeHandlers = [];
  /** @type {ReturnType<typeof installMockFetchRouter> | null} */
  let activeRouter = null;

  return {
    listen(options = {}) {
      const policy = resolveUnhandledPolicy(options, "bypass");
      if (activeRouter) {
        if (
          "configure" in activeRouter &&
          typeof activeRouter.configure === "function"
        ) {
          activeRouter.configure({ onUnhandledRequest: policy });
        }
        return;
      }
      activeRouter = installMockFetchRouter({
        handlers: baseHandlers,
        target: globalThis,
        baseUrl: options?.baseUrl,
        onUnhandledRequest: policy,
      });
      if (pendingRuntimeHandlers.length > 0) {
        activeRouter.use(...pendingRuntimeHandlers);
      }
    },
    use(...extraHandlers) {
      pendingRuntimeHandlers = [...extraHandlers, ...pendingRuntimeHandlers];
      if (activeRouter) {
        activeRouter.use(...extraHandlers);
      }
    },
    resetHandlers(...nextHandlers) {
      pendingRuntimeHandlers = [];
      if (nextHandlers.length > 0) {
        baseHandlers = [...nextHandlers];
      }
      if (activeRouter) {
        activeRouter.resetHandlers(...nextHandlers);
      }
    },
    close() {
      pendingRuntimeHandlers = [];
      if (activeRouter) {
        activeRouter.uninstall();
        activeRouter = null;
      }
    },
  };
}

/**
 * Builds a singleton browser demo/opt-in mock gateway starter (`startMockGateway`)
 * backed by `installMockFetchRouter` with zero Service Worker registration.
 *
 * @param {{
 *   getHandlers: () => MockRequestHandler[],
 *   isDemoBuild: (env?: Record<string, any>) => boolean,
 *   getDefaultEnv?: () => Record<string, any> | undefined,
 *   startedLogMessage?: string,
 *   warningLogPrefix?: string,
 * }} config
 */
export function createMockGatewayStarter(config) {
  /** @type {ReturnType<typeof installMockFetchRouter> | null} */
  let singletonController = null;

  /**
   * @param {{
   *   env?: Record<string, any>,
   *   target?: typeof globalThis,
   *   baseUrl?: string,
   *   handlers?: MockRequestHandler[],
   *   onUnhandledRequest?: "bypass" | "warn" | "error",
   *   quiet?: boolean,
   * }} [customOptions]
   */
  const start = async (customOptions = {}) => {
    const env = customOptions.env ?? config.getDefaultEnv?.() ?? {};
    const shouldStart =
      env?.MODE === "demo" ||
      env?.VITE_DEMO_MODE === "true" ||
      env?.VITE_ENABLE_MSW === "true" ||
      Boolean(config.isDemoBuild(env));

    if (!shouldStart) {
      return null;
    }

    const useDefaultTarget = customOptions.target === undefined;
    const target = customOptions.target ?? globalThis;
    if (useDefaultTarget && singletonController) {
      return singletonController;
    }

    try {
      const controller = installMockFetchRouter({
        handlers: customOptions.handlers ?? config.getHandlers(),
        target,
        baseUrl: customOptions.baseUrl,
        onUnhandledRequest: customOptions.onUnhandledRequest ?? "bypass",
      });
      if (useDefaultTarget) {
        singletonController = controller;
      }
      if (!customOptions.quiet && config.startedLogMessage) {
        console.info(config.startedLogMessage);
      }
      return controller;
    } catch (err) {
      console.warn(
        config.warningLogPrefix || "[Mock Gateway] Router startup warning:",
        err instanceof Error ? err.message : err
      );
      return null;
    }
  };

  start.reset = () => {
    if (singletonController) {
      singletonController.uninstall();
      singletonController = null;
    }
  };

  return start;
}

/**
 * Evaluates an unhandled request at the mock gateway catch-all boundary.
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
