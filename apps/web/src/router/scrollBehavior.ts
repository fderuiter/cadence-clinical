import type { RouteLocationNormalized, RouterScrollBehavior } from "vue-router";
import {
  FOCUS_RING_CLEARANCE_PX,
  getActiveStickyChromeHeightPx,
} from "../utils/stickyChromeOffset";

const CANVAS_SURFACE_QUERY_KEYS = [
  "stage",
  "section",
  "site",
  "participant",
  "form",
  "spec",
  "visit",
  "observation",
] as const;

export function normalizeRouteQueryValue(val: unknown): string {
  if (Array.isArray(val)) {
    return typeof val[0] === "string" ? val[0].trim() : "";
  }
  return typeof val === "string" ? val.trim() : "";
}

export const appScrollBehavior: RouterScrollBehavior = (
  to: RouteLocationNormalized,
  from: RouteLocationNormalized,
  savedPosition
) => {
  if (savedPosition) {
    return savedPosition;
  }
  if (to?.hash) {
    return {
      el: to.hash,
      top: getActiveStickyChromeHeightPx() + FOCUS_RING_CLEARANCE_PX,
    };
  }
  if (!from || (!from.name && (!from.matched || from.matched.length === 0))) {
    return { top: 0, left: 0 };
  }
  if (to.path === from.path && to.name === "study") {
    const surfaceChanged = CANVAS_SURFACE_QUERY_KEYS.some(
      (key) =>
        normalizeRouteQueryValue(to.query?.[key]) !==
        normalizeRouteQueryValue(from.query?.[key])
    );
    if (!surfaceChanged) {
      return false;
    }
  }
  return { top: 0, left: 0 };
};
