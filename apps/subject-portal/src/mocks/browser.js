import {
  createMockGatewayStarter,
  installMockFetchRouter,
  normalizeMockBasePath,
} from "ui/testing";
import { isDemoBuild } from "../utils/demoMode.js";
import { gatewayHandlers } from "./handlers.js";

export function normalizePortalBasePath(
  baseUrl = import.meta.env?.BASE_URL || "/subject-portal/"
) {
  return normalizeMockBasePath(baseUrl, "/subject-portal/");
}

export function installPortalMockRouter(options = {}) {
  return installMockFetchRouter({
    handlers: gatewayHandlers,
    ...options,
  });
}

export const startMockGateway = createMockGatewayStarter({
  getHandlers: () => gatewayHandlers,
  isDemoBuild,
  getDefaultEnv: () => import.meta.env,
  startedLogMessage:
    "[Mock Gateway] In-process fetch router started for Subject Portal API Gateway simulation.",
  warningLogPrefix:
    "[Mock Gateway] Subject portal fetch router startup warning:",
});

export const startMswWorker = startMockGateway;
