import {
  CHANGE_REASON_HEADER,
  IDEMPOTENCY_KEY_HEADER,
  SIG_TOKEN_HEADER,
  encodeChangeReason,
  parseContentDispositionFilename,
} from "ui";
import {
  applyDemoIdentityHeaders,
  buildNormalizedGatewayHeaders,
  fetchWithSingleFlightRetry,
  getBearerTokenOrPromise,
} from "./authorization.js";
import { ApiError } from "../utils/apiErrors.js";
import { isDemoBuild } from "../utils/demoMode";
import { buildGatewayApiError, getBaseUrl, resolveGatewayUrl } from "./client";

export { ApiError, getBaseUrl, resolveGatewayUrl };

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
}

export interface GatewayStreamResult {
  blob: Blob;
  filename: string;
  contentType: string;
  status: number;
  headers: Headers;
}

function isPlainJsonBody(body: GatewayRequestOptions["body"]): body is object {
  return (
    Boolean(body) &&
    typeof body === "object" &&
    !(typeof FormData !== "undefined" && body instanceof FormData) &&
    !(typeof Blob !== "undefined" && body instanceof Blob) &&
    !(
      typeof URLSearchParams !== "undefined" && body instanceof URLSearchParams
    ) &&
    !(body instanceof ArrayBuffer || ArrayBuffer.isView(body)) &&
    !(typeof ReadableStream !== "undefined" && body instanceof ReadableStream)
  );
}

async function parseErrorPayload(response: Response): Promise<unknown> {
  try {
    if (typeof response.clone === "function")
      return await response.clone().json();
    if (typeof response.json === "function") return await response.json();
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
    out[CANONICAL_HEADER_NAMES[key.toLowerCase()] ?? key] = value;
  });
  return out;
}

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
    ...restInit
  } = options;

  const url = resolveGatewayUrl(path, params);
  const isForm = typeof FormData !== "undefined" && body instanceof FormData;
  const isJson = !isForm && isPlainJsonBody(body);
  const serializedBody = isForm
    ? body
    : isJson
      ? JSON.stringify(body)
      : body !== undefined && body !== null
        ? (body as BodyInit)
        : undefined;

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
    if (token) headers.set("Authorization", `Bearer ${token}`);
  }

  if (isDemoBuild()) applyDemoIdentityHeaders(headers);

  if (isForm) {
    headers.delete("Content-Type");
  } else if (isJson && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  const response = await fetchWithSingleFlightRetry(
    url,
    {
      ...restInit,
      method: resolvedMethod,
      headers: headersToPlainObject(headers),
      ...(serializedBody !== undefined ? { body: serializedBody } : {}),
    },
    { canRetry: !hadExplicitAuth }
  );

  if (response.ok === false) {
    throw buildGatewayApiError(
      response.status ?? null,
      response.statusText ?? null,
      await parseErrorPayload(response)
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
