import {
  CHANGE_REASON_HEADER,
  IDEMPOTENCY_KEY_HEADER,
  SIG_TOKEN_HEADER,
  encodeChangeReason,
  extractProblemDetail,
  parseContentDispositionFilename,
} from "ui";
import {
  applyDemoIdentityHeaders,
  buildNormalizedGatewayHeaders,
  fetchWithSingleFlightRetry,
  getBearerTokenOrPromise,
  notifySubscriptionExpiredIfNeeded,
} from "./authorization.js";
import { ApiError } from "../utils/apiErrors.js";
import { isDemoBuild, resolveGatewayBaseUrl } from "../utils/demoMode";

export { ApiError };

export interface GatewayRequestOptions extends Omit<
  RequestInit,
  "body" | "headers"
> {
  body?: BodyInit | object | null;
  headers?: HeadersInit;
  params?: Record<string, string | number | boolean | null | undefined>;
  changeReason?: string | null;
  sigToken?: string | null;
  idempotencyKey?: string | null;
  asRequest?: boolean;
}

export interface GatewayStreamResult {
  blob: Blob;
  filename: string;
  contentType: string;
  status: number;
  headers: Headers;
}

export function getBaseUrl(): string {
  return resolveGatewayBaseUrl();
}

export function resolveGatewayUrl(
  path: string,
  params?: GatewayRequestOptions["params"]
): string {
  let url: string;
  if (/^https?:\/\//i.test(path)) {
    url = path;
  } else {
    const base = getBaseUrl().replace(/\/+$/, "");
    const normalizedPath = path.startsWith("/") ? path : `/${path}`;
    url = `${base}${normalizedPath}`;
  }
  if (params) {
    const search = new URLSearchParams();
    for (const [key, value] of Object.entries(params)) {
      if (value !== undefined && value !== null && value !== "") {
        search.append(key, String(value));
      }
    }
    const qs = search.toString();
    if (qs) {
      url += `${url.includes("?") ? "&" : "?"}${qs}`;
    }
  }
  return url;
}

function isPlainJsonBody(body: GatewayRequestOptions["body"]): body is object {
  if (!body || typeof body !== "object") {
    return false;
  }
  if (typeof FormData !== "undefined" && body instanceof FormData) return false;
  if (typeof Blob !== "undefined" && body instanceof Blob) return false;
  if (
    typeof URLSearchParams !== "undefined" &&
    body instanceof URLSearchParams
  ) {
    return false;
  }
  if (body instanceof ArrayBuffer || ArrayBuffer.isView(body)) return false;
  if (typeof ReadableStream !== "undefined" && body instanceof ReadableStream) {
    return false;
  }
  return true;
}

async function parseErrorPayload(response: Response): Promise<unknown> {
  try {
    if (typeof response.clone === "function") {
      return await response.clone().json();
    }
    if (typeof response.json === "function") {
      return await response.json();
    }
  } catch {
    try {
      if (typeof response.text === "function") {
        const text = await response.text();
        return text ? { detail: text } : null;
      }
    } catch {
      return null;
    }
  }
  return null;
}

function buildGatewayApiError(
  status: number | null,
  statusText: string | null,
  errData: unknown
): ApiError {
  const expiredGuidance = notifySubscriptionExpiredIfNeeded(status, errData);
  const extracted = errData ? extractProblemDetail(errData) : "";
  const detail =
    expiredGuidance ||
    extracted ||
    `Request failed with status ${status ?? 500}`;
  return new ApiError(detail, status, statusText, errData);
}

const CANONICAL_HEADER_NAMES: Record<string, string> = {
  accept: "Accept",
  authorization: "Authorization",
  "content-type": "Content-Type",
  "idempotency-key": IDEMPOTENCY_KEY_HEADER,
  "x-change-justification": "x-change-justification",
  "x-change-reason": CHANGE_REASON_HEADER,
  "x-demo-persona": "X-Demo-Persona",
  "x-sig-token": SIG_TOKEN_HEADER,
  "x-site-id": "X-Site-Id",
  "x-user-id": "X-User-Id",
  "x-user-roles": "X-User-Roles",
};

function headersToPlainObject(headers: Headers): Record<string, string> {
  const out: Record<string, string> = {};
  headers.forEach((value, key) => {
    const canonical = CANONICAL_HEADER_NAMES[key.toLowerCase()] ?? key;
    out[canonical] = value;
  });
  return out;
}

/**
 * Executes an authenticated gateway request (JSON, multipart `FormData`, or raw stream)
 * with dynamic base URL resolution, single-once RFC 8187 `X-Change-Reason` encoding,
 * demo identity headers, single-flight 401 OIDC refresh, and `K.Subscription.Expired` sync.
 */
export async function requestGatewayResponse(
  path: string,
  options: GatewayRequestOptions = {}
): Promise<Response> {
  const {
    body,
    headers: rawHeaders,
    params,
    changeReason,
    sigToken,
    idempotencyKey,
    asRequest,
    ...restInit
  } = options;

  const url = resolveGatewayUrl(path, params);
  let serializedBody: BodyInit | undefined;
  if (typeof FormData !== "undefined" && body instanceof FormData) {
    serializedBody = body;
  } else if (isPlainJsonBody(body)) {
    serializedBody = JSON.stringify(body);
  } else if (body !== undefined && body !== null) {
    serializedBody = body as BodyInit;
  }

  const resolvedMethod = (
    restInit.method ?? (serializedBody !== undefined ? "POST" : "GET")
  ).toUpperCase();

  const headers = buildNormalizedGatewayHeaders(rawHeaders);
  if (
    changeReason &&
    resolvedMethod !== "GET" &&
    resolvedMethod !== "HEAD" &&
    !headers.has(CHANGE_REASON_HEADER)
  ) {
    headers.set(CHANGE_REASON_HEADER, encodeChangeReason(changeReason));
  }
  if (sigToken && !headers.has(SIG_TOKEN_HEADER)) {
    headers.set(SIG_TOKEN_HEADER, sigToken);
  }
  if (idempotencyKey && !headers.has(IDEMPOTENCY_KEY_HEADER)) {
    headers.set(IDEMPOTENCY_KEY_HEADER, idempotencyKey);
  }

  const hadExplicitAuth = headers.has("Authorization");
  if (!hadExplicitAuth) {
    const tokenOrPromise = getBearerTokenOrPromise();
    const token =
      tokenOrPromise && typeof tokenOrPromise === "object"
        ? await tokenOrPromise
        : tokenOrPromise;
    if (token) {
      headers.set("Authorization", `Bearer ${token}`);
    }
  }

  if (isDemoBuild()) {
    applyDemoIdentityHeaders(headers);
  }

  if (typeof FormData !== "undefined" && body instanceof FormData) {
    headers.delete("Content-Type");
  } else if (isPlainJsonBody(body) && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  const requestInit: RequestInit = {
    ...restInit,
    method: resolvedMethod,
    headers: headersToPlainObject(headers),
    ...(serializedBody !== undefined ? { body: serializedBody } : {}),
  };
  const resolvedRequestUrl =
    url.startsWith("/") &&
    typeof globalThis.location?.origin === "string" &&
    globalThis.location.origin.startsWith("http")
      ? `${globalThis.location.origin}${url}`
      : url;
  const response =
    asRequest && typeof Request !== "undefined"
      ? await fetchWithSingleFlightRetry(
          new Request(resolvedRequestUrl, requestInit),
          undefined,
          { canRetry: !hadExplicitAuth }
        )
      : await fetchWithSingleFlightRetry(url, requestInit, {
          canRetry: !hadExplicitAuth,
        });

  if (response.ok === false) {
    const errData = await parseErrorPayload(response);
    throw buildGatewayApiError(
      response.status ?? null,
      response.statusText ?? null,
      errData
    );
  }

  return response;
}

/**
 * Executes an authenticated JSON or multipart gateway request and parses the JSON payload.
 */
export async function requestGatewayJson<T = unknown>(
  path: string,
  options: GatewayRequestOptions = {}
): Promise<T> {
  const response = await requestGatewayResponse(path, options);
  if (response.status === 204) {
    return undefined as T;
  }
  if (typeof response.text === "function") {
    const text = await response.text();
    return text ? (JSON.parse(text) as T) : (undefined as T);
  }
  if (typeof response.json === "function") {
    return (await response.json()) as T;
  }
  return undefined as T;
}

/**
 * Executes an authenticated binary/stream gateway request and returns the Blob,
 * parsed `Content-Disposition` filename, content-type, status, and response headers.
 */
export async function requestGatewayStream(
  path: string,
  fallbackFilename = "download.bin",
  options: GatewayRequestOptions = {}
): Promise<GatewayStreamResult> {
  const response = await requestGatewayResponse(path, options);
  const blob =
    typeof response.blob === "function"
      ? await response.blob()
      : new Blob([
          typeof response.text === "function" ? await response.text() : "",
        ]);
  const headers =
    typeof Headers !== "undefined" && response.headers instanceof Headers
      ? response.headers
      : new Headers(response.headers);
  const contentType =
    headers.get("content-type") || blob.type || "application/octet-stream";
  const filename = parseContentDispositionFilename(
    headers.get("content-disposition"),
    fallbackFilename
  );
  return {
    blob,
    filename,
    contentType,
    status: response.status ?? 200,
    headers,
  };
}
