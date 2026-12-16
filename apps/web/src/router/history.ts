import {
  createWebHashHistory,
  createWebHistory,
  type RouterHistory,
} from "vue-router";
import { isDemoBuild } from "../utils/demoMode.js";

export interface AppHistoryEnv {
  BASE_URL?: string;
  MODE?: string;
  VITE_DEMO_MODE?: string;
  [key: string]: unknown;
}

function syncDemoHashUrl(base: string): void {
  if (
    typeof window === "undefined" ||
    !window.location ||
    window.location.hash
  ) {
    return;
  }
  const normalizedBase = (base || "/").replace(/\/$/, "");
  const { pathname, search } = window.location;
  if (!normalizedBase || !pathname.startsWith(`${normalizedBase}/`)) {
    return;
  }
  const subpath = pathname.slice(normalizedBase.length);
  if (subpath && subpath !== "/" && subpath !== "/index.html") {
    window.history.replaceState(
      window.history.state,
      "",
      `${normalizedBase}/#${subpath}${search}`
    );
  }
}

export function createAppHistory(
  env: AppHistoryEnv = import.meta.env,
  base: string = env?.BASE_URL || "/cadence-clinical/"
): RouterHistory {
  if (isDemoBuild(env)) {
    syncDemoHashUrl(base);
    return createWebHashHistory(base);
  }
  return createWebHistory(base);
}
