import {
  createMockGatewayStarter,
  installMockFetchRouter,
  normalizeMockBasePath,
} from "ui/testing";
import { isDemoBuild } from "../utils/demoMode.js";
import { gatewayHandlers } from "./handlers.js";

export function normalizeBasePath(baseUrl = import.meta.env?.BASE_URL) {
  return normalizeMockBasePath(baseUrl, "/");
}

export function installWebMockRouter(options = {}) {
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
    "[Mock Gateway] In-process fetch router started for Web App API Gateway simulation.",
  warningLogPrefix: "[Mock Gateway] Web app fetch router startup warning:",
});

export const startMswWorker = startMockGateway;
