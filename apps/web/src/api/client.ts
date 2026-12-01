import {
  CHANGE_REASON_HEADER,
  encodeChangeReason,
  ensureEncodedChangeReasonHeader,
  extractProblemDetail,
} from "ui";
import createClient, { type Middleware } from "openapi-fetch";
import {
  applyDemoIdentityHeaders,
  fetchWithSingleFlightRetry,
  getBearerToken,
  notifySubscriptionExpiredIfNeeded,
  rebuildRequest,
} from "./authorization.js";
import { ApiError } from "../utils/apiErrors.js";
import { isDemoBuild, resolveGatewayBaseUrl } from "../utils/demoMode";
import {
  requestGatewayJson,
  requestGatewayResponse,
  requestGatewayStream,
  type GatewayRequestOptions,
  type GatewayStreamResult,
} from "./gatewayTransport";

export {
  ApiError,
  requestGatewayJson,
  requestGatewayResponse,
  requestGatewayStream,
  type GatewayRequestOptions,
  type GatewayStreamResult,
};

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

export function getAuthMiddleware(): Middleware {
  return {
    async onRequest({ request, options }) {
      if (!request.headers.has("Authorization")) {
        const token = await getBearerToken();
        if (token) {
          request.headers.set("Authorization", `Bearer ${token}`);
        }
      }
      if (isDemoBuild()) {
        applyDemoIdentityHeaders(request.headers);
      }

      // openapi-fetch copies custom init keys (like `changeReason`) onto the Request object; the
      // middleware `options` only holds the client's merged options (baseUrl, fetch, serializers).
      const changeReason = ((request as unknown as Record<string, unknown>)
        .changeReason ??
        (options as unknown as Record<string, unknown>)?.changeReason) as
        string | undefined;
      if (changeReason && !request.headers.has(CHANGE_REASON_HEADER)) {
        request.headers.set(
          CHANGE_REASON_HEADER,
          encodeChangeReason(changeReason)
        );
      } else if (request.headers.has(CHANGE_REASON_HEADER)) {
        request.headers.set(
          CHANGE_REASON_HEADER,
          ensureEncodedChangeReasonHeader(
            request.headers.get(CHANGE_REASON_HEADER)
          )
        );
      }

      return request;
    },
  };
}

async function dispatchWithDynamicBase(
  initialBaseUrl: string,
  input: RequestInfo | URL,
  init?: RequestInit
): Promise<Response> {
  const currentBase = getBaseUrl().replace(/\/+$/, "");
  const initialBase = initialBaseUrl.replace(/\/+$/, "");
  if (
    currentBase !== initialBase &&
    input instanceof Request &&
    input.url.startsWith(`${initialBase}/`)
  ) {
    const rewrittenUrl = `${currentBase}${input.url.slice(initialBase.length)}`;
    const rewrittenRequest = await rebuildRequest(input.clone(), rewrittenUrl);
    return fetchWithSingleFlightRetry(rewrittenRequest, init);
  }
  return fetchWithSingleFlightRetry(input, init);
}

function ensureResponseText(response: Response): Response {
  if (!response) return response;
  const needsText =
    typeof response.text !== "function" && typeof response.json === "function";
  const needsHeaders = typeof response.headers?.get !== "function";
  const needsStatus = typeof response.status !== "number";
  if (!needsText && !needsHeaders && !needsStatus) return response;
  return Object.assign(
    Object.create(Object.getPrototypeOf(response)),
    response,
    needsHeaders && {
      headers: new Headers(
        (response.headers as HeadersInit | undefined) ?? {
          "Content-Type": "application/json",
        }
      ),
    },
    needsStatus && { status: response.ok === false ? 500 : 200 },
    needsText && {
      text: async () => {
        const body = await response.json();
        return body === undefined ? "" : JSON.stringify(body);
      },
    }
  );
}

export function createOpenApiClient<T extends {} = Record<string, unknown>>(
  baseUrl?: string
) {
  const hasExplicitBaseUrl = baseUrl !== undefined;
  let inner: ReturnType<typeof createClient<T>> | null = null;
  const pendingMiddleware: Middleware[] = [];

  const getInner = () => {
    if (!inner) {
      const initialClientBase = baseUrl ?? getBaseUrl();
      inner = createClient<T>({
        baseUrl: initialClientBase,
        fetch: async (input: RequestInfo | URL, init?: RequestInit) =>
          ensureResponseText(
            await (hasExplicitBaseUrl
              ? fetchWithSingleFlightRetry(input, init)
              : dispatchWithDynamicBase(initialClientBase, input, init))
          ),
      });
      inner.use(getAuthMiddleware());
      for (const mw of pendingMiddleware) {
        inner.use(mw);
      }
    }
    return inner;
  };

  return new Proxy({} as ReturnType<typeof createClient<T>>, {
    get(_target, prop, receiver) {
      if (prop === "use" && !inner) {
        return (...middlewares: Middleware[]) => {
          pendingMiddleware.push(...middlewares);
        };
      }
      const target = getInner();
      const value = Reflect.get(target, prop, receiver);
      return typeof value === "function" ? value.bind(target) : value;
    },
  });
}

export async function unwrapResponse<T>(
  promise: Promise<{ data?: T; error?: unknown; response: Response }>
): Promise<T> {
  const { data, error, response } = await promise;
  if (error || !response.ok) {
    throw buildGatewayApiError(
      response?.status ?? null,
      response?.statusText ?? null,
      error || null
    );
  }
  return data as T;
}
