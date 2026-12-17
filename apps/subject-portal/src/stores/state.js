// `state`: one reactive object over all the portal's Pinia stores.
//
// The feature modules (and the tests, through `src/index.js`) read and write
// `state.<key>` exactly as they did when the portal kept a single module-level
// `reactive()` object. Each top-level key belongs to the store that declares
// it; a key no store declares is kept on the ui store, as the old object
// accepted new keys. Reads and writes go straight to the store's reactive
// `$state`, so templates, `watch` and `computed` track them as before.
import {
  DEFAULT_DEMO_PARTICIPANT,
  DEFAULT_DEMO_SITE,
  DEMO_SPONSOR,
  DEMO_STUDY,
} from "demo-fixtures";
import { pinia } from "./pinia.js";
import { useAuditStore } from "./audit.js";
import { useComplianceStore } from "./compliance.js";
import { useConsentStore } from "./consent.js";
import { useInboxStore } from "./inbox.js";
import { useSessionStore } from "./session.js";
import { useSyncStore } from "./sync.js";
import { useTasksStore } from "./tasks.js";
import { useUiStore } from "./ui.js";
import { useWalletStore } from "./wallet.js";

const storeFactories = [
  useSessionStore,
  useTasksStore,
  useComplianceStore,
  useInboxStore,
  useConsentStore,
  useSyncStore,
  useWalletStore,
  useAuditStore,
  useUiStore,
];

const stores = storeFactories.map((useStore) => useStore(pinia));

const owners = new Map();
for (const store of stores) {
  for (const key of Object.keys(store.$state)) owners.set(key, store);
}
const fallbackStore = useUiStore(pinia);
const initialUiKeys = new Set(Object.keys(fallbackStore.$state));

function revokeWalletPreviewUrl(walletStore) {
  const previewUrl = walletStore.expenseOcr?.previewUrl;
  if (typeof previewUrl !== "string" || !previewUrl.startsWith("blob:")) return;
  if (typeof URL === "undefined" || typeof URL.revokeObjectURL !== "function") {
    return;
  }
  try {
    URL.revokeObjectURL(previewUrl);
  } catch {
    // Ignore object URL revocation failures in restricted environments.
  }
}

function clearDynamicUiKeys() {
  for (const key of Object.keys(fallbackStore.$state)) {
    if (!initialUiKeys.has(key)) {
      delete fallbackStore.$state[key];
    }
  }
}

function applyDemoSessionDefaults(sessionStore) {
  Object.assign(sessionStore.session, {
    userId: DEFAULT_DEMO_PARTICIPANT?.subjectCode || null,
    tenantId: null,
    studyId: DEMO_STUDY?.code || null,
    siteId: DEFAULT_DEMO_SITE?.code || null,
    sponsorCode: DEMO_SPONSOR?.code || null,
    token: null,
    isOfflineMode: true,
    isDemoMode: true,
    sessionExpired: false,
  });
}

function applySignedOutSessionState(sessionStore, walletStore) {
  Object.assign(sessionStore.session, {
    userId: null,
    tenantId: null,
    studyId: null,
    siteId: null,
    sponsorCode: null,
    token: null,
    isOfflineMode: false,
    isDemoMode: false,
    sessionExpired: false,
  });
  walletStore.walletStudyId = null;
  walletStore.walletSiteId = null;
  walletStore.expenseForm.studyId = null;
  walletStore.expenseForm.siteId = null;
}

/**
 * Resets all 9 registered participant Pinia stores and revokes any active
 * receipt OCR `blob:` object URLs so zero PHI or financial PII leaks across sessions.
 */
export function resetAllParticipantStores({
  preserveDemoDefaults = false,
} = {}) {
  const walletStore = useWalletStore(pinia);
  revokeWalletPreviewUrl(walletStore);
  for (const store of stores) {
    store.$reset();
  }
  clearDynamicUiKeys();
  const sessionStore = useSessionStore(pinia);
  if (preserveDemoDefaults) {
    applyDemoSessionDefaults(sessionStore);
  } else {
    applySignedOutSessionState(sessionStore, walletStore);
  }
}

// Vue's own markers (`__v_isRef`, `__v_skip`, ...) and symbols stay on the
// facade itself, so it is never mistaken for a ref or a store property.
const isOwnKey = (key) => typeof key === "symbol" || key.startsWith("__v_");

export const state = new Proxy(
  {},
  {
    get(target, key) {
      if (isOwnKey(key)) return Reflect.get(target, key);
      return (owners.get(key) || fallbackStore).$state[key];
    },
    set(target, key, value) {
      if (isOwnKey(key)) return Reflect.set(target, key, value);
      (owners.get(key) || fallbackStore).$state[key] = value;
      return true;
    },
  }
);
