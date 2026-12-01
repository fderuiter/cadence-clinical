import { installMockFetchRouter, normalizeMockBasePath } from "ui/testing";
import { isDemoBuild } from "../utils/demoMode.js";
import { gatewayHandlers } from "./handlers.js";

export function normalizePortalBasePath(
  baseUrl = import.meta.env?.BASE_URL || "/subject-portal/"
) {
  return normalizeMockBasePath(baseUrl, "/subject-portal/");
}

export async function startMswWorker(customOptions = {}) {
  const target =
    customOptions.target ?? (typeof window !== "undefined" ? window : null);
  if (!target || typeof target.fetch !== "function") {
    return null;
  }

  const resolvedEnv = customOptions.env ?? import.meta.env;
  const scope = normalizePortalBasePath(customOptions.baseUrl);
  const controller = await installMockFetchRouter({
    target,
    baseUrl: customOptions.baseUrl,
    handlers: customOptions.handlers ?? gatewayHandlers,
    onUnhandledRequest: isDemoBuild(resolvedEnv) ? "error" : "bypass",
    quiet: Boolean(customOptions.quiet),
    startedLogMessage:
      "[MockGateway] In-process fetch router started for Subject Portal API Gateway simulation.",
  });

  if (!controller) {
    return null;
  }
  controller.scope = scope;
  return controller;
}

export const startMockGateway = startMswWorker;
