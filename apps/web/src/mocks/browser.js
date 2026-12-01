import { installMockFetchRouter, normalizeMockBasePath } from "ui/testing";
import {
  applyDemoIdentityHeaders,
  getBearerToken,
  installAuthorizedFetch,
  isGatewayRequest,
} from "../api/authorization.js";
import { isDemoBuild } from "../utils/demoMode.js";
import { gatewayHandlers } from "./handlers.js";

export function normalizeBasePath(baseUrl = import.meta.env?.BASE_URL) {
  return normalizeMockBasePath(baseUrl, "/");
}

export async function prepareWebGatewayRequest({
  url,
  headers,
  target = globalThis,
}) {
  if (!isGatewayRequest(url.href, target?.location)) {
    return;
  }
  if (!headers.has("Authorization")) {
    const token = await getBearerToken();
    if (token) {
      headers.set("Authorization", `Bearer ${token}`);
    }
  }
  if (isDemoBuild()) {
    applyDemoIdentityHeaders(headers);
  }
}

export async function startMswWorker(customOptions = {}) {
  const target =
    customOptions.target ?? (typeof window !== "undefined" ? window : null);
  if (!target || typeof target.fetch !== "function") {
    return null;
  }

  if (target.fetch.__cadenceMockWrappedAuthorized) {
    return target.fetch.__cadenceMockWrappedAuthorized;
  }

  const wasAuthorized = Boolean(
    target.fetch.__cadenceAuthorized &&
    typeof target.fetch.__cadenceOriginalFetch === "function"
  );
  if (wasAuthorized) {
    target.fetch = target.fetch.__cadenceOriginalFetch;
  }

  const resolvedEnv = customOptions.env ?? import.meta.env;
  const scope = normalizeBasePath(customOptions.baseUrl);
  const controller = await installMockFetchRouter({
    target,
    baseUrl: customOptions.baseUrl,
    handlers: customOptions.handlers ?? gatewayHandlers,
    prepareRequest: prepareWebGatewayRequest,
    onUnhandledRequest: isDemoBuild(resolvedEnv) ? "error" : "bypass",
    quiet: Boolean(customOptions.quiet),
    startedLogMessage:
      "[MockGateway] In-process fetch router started for Web App API Gateway simulation.",
  });

  if (!controller) {
    if (wasAuthorized) {
      installAuthorizedFetch(target);
    }
    return null;
  }

  controller.scope = scope;
  if (wasAuthorized) {
    const innerStop = controller.stop.bind(controller);
    installAuthorizedFetch(target);
    target.fetch.__cadenceMockWrappedAuthorized = controller;
    controller.stop = () => {
      if (
        target.fetch?.__cadenceAuthorized &&
        typeof target.fetch.__cadenceOriginalFetch === "function"
      ) {
        target.fetch = target.fetch.__cadenceOriginalFetch;
      }
      innerStop();
      installAuthorizedFetch(target);
    };
  }
  return controller;
}

export const startMockGateway = startMswWorker;
