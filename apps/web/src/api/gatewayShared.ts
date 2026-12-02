import { extractProblemDetail } from "ui";
import { notifySubscriptionExpiredIfNeeded } from "./authorization.js";
import { ApiError } from "../utils/apiErrors.js";
import { resolveGatewayBaseUrl } from "../utils/demoMode";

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
  let url = /^https?:\/\//i.test(path)
    ? path
    : `${getBaseUrl().replace(/\/+$/, "")}${path.startsWith("/") ? path : `/${path}`}`;
  if (params) {
    const search = new URLSearchParams();
    for (const [key, value] of Object.entries(params)) {
      if (value !== undefined && value !== null && value !== "") {
        search.append(key, String(value));
      }
    }
    const qs = search.toString();
    if (qs) url += `${url.includes("?") ? "&" : "?"}${qs}`;
  }
  return url;
}

export function buildGatewayApiError(
  status: number | null,
  statusText: string | null,
  errData: unknown
): ApiError {
  const detail =
    notifySubscriptionExpiredIfNeeded(status, errData) ||
    (errData ? extractProblemDetail(errData) : "") ||
    `Request failed with status ${status ?? 500}`;
  return new ApiError(detail, status, statusText, errData);
}
