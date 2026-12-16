export * from "./builders.js";
export * from "./signing.js";
export * from "./session.js";
export * from "./callerScope.js";
export * from "./econsent.js";
export * from "./transport.js";
export * from "./components.js";
export * from "./composables.js";
export * from "./icons.js";

/**
 * @typedef {"bell" | "globe" | "help-circle" | "info" | "menu" | "search" | "x"} ClinicalShellIconName
 */

/**
 * @typedef {"alert-circle" | "alert-triangle" | "book-open" | "calendar" | "camera" | "check" | "check-circle" | "chevron-down" | "chevron-left" | "chevron-right" | "chevron-up" | "clipboard-list" | "clock" | "copy" | "download" | "edit" | "external-link" | "file-signature" | "file-text" | "flask-conical" | "folder" | "lock" | "mail" | "message-square" | "mic" | "phone" | "plus" | "refresh" | "shield-check" | "sparkles" | "stethoscope" | "ticket" | "trash" | "trending-up" | "unlock" | "upload" | "users" | "video" | "wallet" | "x-circle"} ClinicalRouteIconName
 */

/**
 * @typedef {ClinicalShellIconName | ClinicalRouteIconName} ClinicalIconName
 */

// Dynamic Hover Pointer Capability Detection (invoked explicitly by app entrypoints
// so packages/ui honors "sideEffects": ["*.css"] for clean subpath tree-shaking).
export function initHoverDetection() {
  if (typeof window !== "undefined" && typeof document !== "undefined") {
    if (typeof window.matchMedia === "function") {
      const mediaQuery = window.matchMedia("(hover: hover)");
      const updateHoverClass = (e) => {
        if (e.matches) {
          document.body.classList.add("can-hover");
        } else {
          document.body.classList.remove("can-hover");
        }
      };

      updateHoverClass(mediaQuery);
      if (mediaQuery.addEventListener) {
        mediaQuery.addEventListener("change", updateHoverClass);
      } else if (mediaQuery.addListener) {
        mediaQuery.addListener(updateHoverClass);
      }
    } else {
      document.body.classList.add("can-hover");
    }
  }
}
