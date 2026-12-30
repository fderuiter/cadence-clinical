export const DEFAULT_AUTH_RETURN_URL_KEY: string;
export const DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS: number;
export const WORKSPACE_SESSION_CHANNEL: string;
export const WORKSPACE_SESSION_STORAGE_KEY: string;
export function sanitizeReturnUrl(
  rawUrl: string | null | undefined,
  options?: { baseOrigin?: string }
): string | null;
export function saveAuthReturnUrl(
  url: string | null | undefined,
  options?: { storage?: Storage | null; key?: string; baseOrigin?: string }
): string | null;
export function peekAuthReturnUrl(options?: {
  storage?: Storage | null;
  key?: string;
  baseOrigin?: string;
}): string | null;
export function consumeAuthReturnUrl(options?: {
  storage?: Storage | null;
  key?: string;
  baseOrigin?: string;
}): string | null;
export function clearAuthReturnUrl(options?: {
  storage?: Storage | null;
  key?: string;
}): void;
export function resolveOidcRedirectUri(
  targetPathOrUrl?: string | null,
  options?: { origin?: string; basePath?: string }
): string;
export function isStepUpAuthFailure(
  url: string | URL | null | undefined,
  status: number,
  errorBody?: any
): boolean;

export interface OidcTokenRefreshResult {
  ok: boolean;
  refreshed: boolean;
  token: string | null;
  error?: any;
}

export interface OidcSessionCoordinator {
  attachKeycloak: (keycloakInstance: any) => any;
  resolveKeycloak: () => any;
  ensureFreshToken: (minValidity?: number) => Promise<OidcTokenRefreshResult>;
  refreshOnUnauthorized: (options?: {
    returnUrl?: string | null;
  }) => Promise<OidcTokenRefreshResult>;
  markSessionExpired: (options?: {
    reason?: string;
    error?: any;
    returnUrl?: string | null;
  }) => string | null;
  markAuthenticated: (token?: string | null) => void;
  beginVoluntaryLogout: () => void;
  reset: () => void;
  isSessionExpired: () => boolean;
  isRefreshing: () => boolean;
  saveReturnUrl: (url: string | null | undefined) => string | null;
  peekReturnUrl: () => string | null;
  consumeReturnUrl: () => string | null;
}

export function createOidcSessionCoordinator(options?: {
  getKeycloak?: () => any;
  minValiditySeconds?: number;
  forceRefreshMinValiditySeconds?: number;
  onTokenRefreshed?: (token: string | null, keycloak: any) => void;
  onSessionExpired?: (context: {
    reason: string;
    error?: any;
    returnUrl: string | null;
  }) => void;
  onAuthLogout?: () => void;
  getCurrentReturnUrl?: () => string | null;
  storage?: Storage | null;
  returnUrlKey?: string;
}): OidcSessionCoordinator;

export interface CrossTabSessionEvent {
  type: string;
  reason: string;
  originTabId: string;
  timestampUtc: string;
}

export interface CrossTabSessionBus {
  channelName: string;
  storageKey: string;
  tabId: string;
  start: () => void;
  broadcast: (event: {
    type?: string;
    reason?: string;
  }) => CrossTabSessionEvent | null;
  subscribe: (listener: (event: CrossTabSessionEvent) => void) => () => void;
  dispose: () => void;
  isStarted: () => boolean;
}

export function createCrossTabSessionBus(options?: {
  channelName?: string;
  storageKey?: string;
  tabId?: string;
  onEvent?: (event: CrossTabSessionEvent) => void;
  windowTarget?: Window | null;
  broadcastChannelCtor?: typeof BroadcastChannel | null;
  storage?: Storage | null;
}): CrossTabSessionBus;

export interface PrivilegedIdleMonitor {
  timeoutMs: number;
  start: () => void;
  stop: () => void;
  recordActivity: () => void;
  isRunning: () => boolean;
  getRemainingMs: () => number;
}

export function createPrivilegedIdleMonitor(options?: {
  timeoutMs?: number;
  throttleMs?: number;
  onIdle?: (context: { reason: string; idleMs: number }) => void;
  activityEvents?: readonly string[];
  windowTarget?: Window | null;
  documentTarget?: Document | null;
  now?: () => number;
  setTimeoutImpl?: typeof setTimeout;
  clearTimeoutImpl?: typeof clearTimeout;
}): PrivilegedIdleMonitor;
