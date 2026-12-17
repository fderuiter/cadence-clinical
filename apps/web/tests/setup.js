import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, beforeEach, vi, expect } from "vitest";
import { config } from "@vue/test-utils";
import { toBeAccessible } from "ui/vitest";
import * as usdmSchemas from "usdm-schemas";
import { i18n } from "../src/i18n/index.js";

const setupDir = path.dirname(fileURLToPath(import.meta.url));
const sharedTokensCssPath = path.resolve(
  setupDir,
  "../../../packages/ui/tokens.css"
);
if (
  typeof document !== "undefined" &&
  !document.getElementById("cadence-shared-ui-tokens") &&
  fs.existsSync(sharedTokensCssPath)
) {
  const styleEl = document.createElement("style");
  styleEl.id = "cadence-shared-ui-tokens";
  styleEl.textContent = fs.readFileSync(sharedTokensCssPath, "utf8");
  document.head.appendChild(styleEl);
}

globalThis.__CADENCE_USDM_SCHEMAS__ = usdmSchemas;

config.global.plugins = [i18n];

expect.extend({
  toBeAccessible,
});

beforeEach(async () => {
  const pending = globalThis.__CADENCE_LAZY_OVERLAY_PROMISES__;
  while (pending && pending.size > 0) {
    await Promise.all(Array.from(pending));
  }
});

afterEach(async () => {
  const pending = globalThis.__CADENCE_LAZY_OVERLAY_PROMISES__;
  while (pending && pending.size > 0) {
    await Promise.allSettled(Array.from(pending));
  }
});

// In-memory Storage mock for jsdom environment
class LocalStorageMock {
  constructor() {
    this.store = {};
  }

  clear() {
    this.store = {};
  }

  getItem(key) {
    return this.store[key] !== undefined ? this.store[key] : null;
  }

  setItem(key, value) {
    this.store[key] = String(value);
  }

  removeItem(key) {
    delete this.store[key];
  }

  get length() {
    return Object.keys(this.store).length;
  }

  key(index) {
    const keys = Object.keys(this.store);
    return keys[index] || null;
  }
}

const localStorageInstance = new LocalStorageMock();
const sessionStorageInstance = new LocalStorageMock();

const eventTargetProtos = new Set(
  [
    typeof EventTarget !== "undefined" ? EventTarget.prototype : null,
    typeof window !== "undefined" ? window.EventTarget?.prototype : null,
  ].filter((proto) => proto && typeof proto.dispatchEvent === "function")
);

for (const proto of eventTargetProtos) {
  const origDispatchEvent = proto.dispatchEvent;
  proto.dispatchEvent = function (event) {
    if (event && typeof event._vts === "number") {
      let node = this;
      while (node && typeof node === "object") {
        for (const sym of Object.getOwnPropertySymbols(node)) {
          if (sym.description === "_vei") {
            const invokers = node[sym];
            if (invokers && typeof invokers === "object") {
              for (const inv of Object.values(invokers)) {
                if (
                  inv &&
                  typeof inv.attached === "number" &&
                  event._vts <= inv.attached
                ) {
                  event._vts = inv.attached + 1;
                }
              }
            }
          }
        }
        node = node.parentNode || null;
      }
    }
    return origDispatchEvent.call(this, event);
  };
}

if (typeof window !== "undefined") {
  Object.defineProperty(window, "localStorage", {
    value: localStorageInstance,
    writable: true,
    configurable: true,
  });

  Object.defineProperty(window, "sessionStorage", {
    value: sessionStorageInstance,
    writable: true,
    configurable: true,
  });

  if (!window.alert) {
    window.alert = vi.fn();
  }

  // Always install a deterministic default matchMedia stub (matches: false) so
  // jsdom >= 31.3.0 native matchMedia does not match medium-viewport queries
  // against jsdom's default 1024px innerWidth. Tests verifying responsive
  // breakpoints override window.matchMedia explicitly.
  Object.defineProperty(window, "matchMedia", {
    value: vi.fn().mockImplementation((query) => ({
      matches: false,
      media: query,
      onchange: null,
      addListener: vi.fn(),
      removeListener: vi.fn(),
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      dispatchEvent: vi.fn(),
    })),
    writable: true,
    configurable: true,
  });
}
