import { ref } from "vue";
import {
  formatRedactedDiagnosticError,
  redactDiagnosticText,
} from "../utils/diagnosticRedaction";

function logPluginDev(...args) {
  if (import.meta.env.DEV) {
    console.log(...args);
  }
}

function isAbortError(error) {
  return (
    error?.name === "AbortError" ||
    error?.message?.toLowerCase().includes("abort") ||
    error?.statusText === "abort"
  );
}

function resolveRedactedStoreError(error, redactedSummary) {
  if (typeof error === "string") {
    return redactDiagnosticText(error);
  }
  if (typeof error?.message === "string" && error.message.length > 0) {
    return redactDiagnosticText(error.message);
  }
  return redactDiagnosticText(redactedSummary);
}

function ensureTrackedStateProperties(store, trackActions) {
  Object.entries(trackActions).forEach(([actionName, config]) => {
    const loadingKey = config.loading || `${actionName}Loading`;
    const errorKey = config.error || `${actionName}Error`;

    if (!(loadingKey in store)) {
      store[loadingKey] = ref(false);
    }
    if (!(errorKey in store)) {
      store[errorKey] = ref(null);
    }
  });
}

export const stateTrackingPlugin = ({ store, options }) => {
  logPluginDev(
    `[Plugin] stateTrackingPlugin called for store: ${store.$id}, trackActions:`,
    options?.trackActions
  );
  if (!options.trackActions) {
    return;
  }

  // 1. Dynamic Injection: Create and attach state properties if they are not already defined
  ensureTrackedStateProperties(store, options.trackActions);

  // 2. Action Interception via store.$onAction
  store.$onAction(({ name, after, onError }) => {
    const config = options.trackActions[name];
    if (!config) return;

    const loadingKey = config.loading || `${name}Loading`;
    const errorKey = config.error || `${name}Error`;

    logPluginDev(
      `[Plugin] Action start: ${name}, setting ${loadingKey}=true, ${errorKey}=null`
    );
    store[loadingKey] = true;
    store[errorKey] = null;

    after(() => {
      logPluginDev(
        `[Plugin] Action after: ${name}, setting ${loadingKey}=false`
      );
      store[loadingKey] = false;
    });

    onError((error) => {
      const redactedSummary = formatRedactedDiagnosticError(error);
      logPluginDev(
        `[Plugin] Action onError: ${name}, error=${redactedSummary}, setting ${loadingKey}=false, ${errorKey}=error`
      );
      store[loadingKey] = false;
      // Ignore AbortError / canceled requests to avoid UI flashing or false error banners
      if (!isAbortError(error)) {
        store[errorKey] = resolveRedactedStoreError(error, redactedSummary);
      }
    });
  });
};
