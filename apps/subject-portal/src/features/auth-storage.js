// Storage scope and compile-time-gated mock-auth helpers (BEAC-NFR-702, BEAC-NFR-714).
import { allowStorageMockAuth } from "../infrastructure/session-security.js";
import { isDemoBuild } from "../utils/demoMode.js";

function readItem(storage, key) {
  return storage?.getItem(key) || null;
}

function readMockOrOidcKey(port, mockKey, oidcKey) {
  return (
    readItem(port?.session, mockKey) ||
    readItem(port?.local, mockKey) ||
    (oidcKey ? readItem(port?.local, oidcKey) : null)
  );
}

export function readStoredScopeIds(port) {
  try {
    if (
      (import.meta.env.MODE !== "production" || isDemoBuild()) &&
      allowStorageMockAuth()
    ) {
      return {
        storedTenantId: readMockOrOidcKey(
          port,
          "mock_tenant_id",
          "oidc_tenant_id"
        ),
        storedStudyId: readMockOrOidcKey(
          port,
          "mock_study_id",
          "oidc_study_id"
        ),
        storedSiteId: readMockOrOidcKey(port, "mock_site_id", "oidc_site_id"),
      };
    }
    return {
      storedTenantId: readItem(port?.local, "oidc_tenant_id"),
      storedStudyId: readItem(port?.local, "oidc_study_id"),
      storedSiteId: readItem(port?.local, "oidc_site_id"),
    };
  } catch {
    return { storedTenantId: null, storedStudyId: null, storedSiteId: null };
  }
}

export function readMockStorageCredentials(port, { warnOnError = false } = {}) {
  if (
    (import.meta.env.MODE === "production" && !isDemoBuild()) ||
    !allowStorageMockAuth()
  ) {
    return { userId: null, token: null };
  }
  try {
    return {
      userId: readMockOrOidcKey(port, "mock_user_id", null),
      token: readMockOrOidcKey(port, "mock_token", null),
    };
  } catch (err) {
    if (warnOnError) {
      console.warn("Storage access failed:", err);
    }
    return { userId: null, token: null };
  }
}

export function hasInjectedMockStorageAuth(port) {
  if (
    typeof globalThis.window === "undefined" ||
    globalThis.__MOCK_TEST_ENV__
  ) {
    return false;
  }
  const { userId, token } = readMockStorageCredentials(port);
  return Boolean(userId && token);
}

export function hasMockStorageToken(port) {
  return Boolean(readMockStorageCredentials(port).token);
}

export function clearMockStorageAuthKeys(port) {
  if (
    (import.meta.env.MODE === "production" && !isDemoBuild()) ||
    !allowStorageMockAuth()
  ) {
    return;
  }
  for (const key of [
    "mock_user_id",
    "mock_token",
    "mock_study_id",
    "mock_site_id",
    "mock_tenant_id",
  ]) {
    port?.local?.removeItem(key);
    port?.session?.removeItem(key);
  }
}
