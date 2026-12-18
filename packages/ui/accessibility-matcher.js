let cachedAxe = null;
let cachedAxePromise = null;
let axeRunQueue = Promise.resolve();

function getAxe() {
  if (cachedAxe) {
    return Promise.resolve(cachedAxe);
  }
  if (!cachedAxePromise) {
    cachedAxePromise = import("axe-core").then((mod) => {
      cachedAxe = mod.default || mod;
      return cachedAxe;
    });
  }
  return cachedAxePromise;
}

if (globalThis.process?.env?.VITEST) {
  void getAxe();
}

function runAxeSerialized(axe, element, options) {
  const nextRun = axeRunQueue.then(
    () => axe.run(element, options),
    () => axe.run(element, options)
  );
  axeRunQueue = nextRun.then(
    () => undefined,
    () => undefined
  );
  return nextRun;
}

/**
 * Asserts that a standard DOM Element, raw HTML string, or Vue test wrapper is WCAG accessible.
 * Runs an asynchronous accessibility audit using axe-core and reports violations clearly.
 * This helper is centralized in packages/ui to serve both apps/web and apps/subject-portal.
 *
 * @param {Element|string|Object} received - The target DOM Element, raw HTML string, or Vue Wrapper.
 * @param {Object} [customOptions={}] - Optional options to override the default rules and configuration.
 * @returns {Promise<{pass: boolean, message: function}>} Result indicating pass/fail status and description.
 */
export async function toBeAccessible(received, customOptions = {}) {
  let element = received;
  let wrapperToCleanup = null;

  // Normalizing the received parameter into a standard DOM Element
  if (received && typeof received === "object" && received.element) {
    element = received.element;
    if (element && element.nodeType !== 1) {
      if (element.parentElement) {
        element = element.parentElement;
      } else if (element.nextElementSibling) {
        element = element.nextElementSibling;
      } else if (typeof received.html === "function") {
        const container = document.createElement("div");
        container.innerHTML = received.html();
        element = container;
      }
    }
  } else if (typeof received === "string") {
    const container = document.createElement("div");
    container.innerHTML = received;
    element = container;
  }

  if (!element) {
    return {
      pass: false,
      message: () =>
        "Expected a valid DOM element, HTML string, or Vue test wrapper, but received null or undefined.",
    };
  }

  const {
    strictLayoutMode = false,
    rules: customRules = {},
    runOnly: customRunOnly,
    ...restAxeOptions
  } = customOptions || {};

  // Strict Layout Mode validation checks (WCAG 2.4.1 Bypass Blocks & Landmark requirements)
  if (strictLayoutMode || customRules["landmark-one-main"]?.enabled) {
    const hasMain = element.querySelector("main#main-content");
    const hasSkipLink = element.querySelector(
      ".skip-link[href='#main-content']"
    );
    if (!hasMain || !hasSkipLink) {
      return {
        pass: false,
        message: () =>
          `Accessibility strict validation failed:\n` +
          (!hasMain
            ? ` - Missing main landmark element (<main>) with id="main-content"\n`
            : "") +
          (!hasSkipLink
            ? ` - Missing skip-to-content link (.skip-link) with href="#main-content"\n`
            : ""),
      };
    }
  }

  // Default fragment-level bypass rules to support isolated component testing
  const defaultRules = {
    "document-title": { enabled: false },
    "html-has-lang": { enabled: false },
    "landmark-one-main": { enabled: false },
    "page-has-heading-one": { enabled: false },
    region: { enabled: false },
  };

  const strictHeadingDefaults = strictLayoutMode
    ? {
        "page-has-heading-one": { enabled: true },
        "heading-order": { enabled: true },
      }
    : {};

  const mergedRules = {
    ...defaultRules,
    ...strictHeadingDefaults,
    ...customRules,
  };

  // axe-core marks page-has-heading-one as pageLevel, so detached element roots need explicit <main> <h1> verification when opted in
  if (mergedRules["page-has-heading-one"]?.enabled) {
    const mainScope = element.querySelector?.("main") || element;
    const headings = Array.from(
      mainScope.querySelectorAll?.('h1, [role="heading"][aria-level="1"]') || []
    ).filter(
      (h) =>
        !h.closest("[hidden], [inert], [aria-hidden='true']") &&
        h.textContent?.trim()
    );
    if (headings.length !== 1) {
      return {
        pass: false,
        message: () =>
          `Accessibility heading validation failed (page-has-heading-one): expected exactly 1 visible <h1> inside <main>, found ${headings.length}.`,
      };
    }
  }

  // Merge default rules with user-provided options
  const finalOptions = {
    ...restAxeOptions,
    runOnly: customRunOnly || {
      type: "tag",
      values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"],
    },
    rules: mergedRules,
  };

  try {
    // Temporarily attach to body if not already in the document to ensure axe-core can inspect it correctly
    if (!document.body.contains(element)) {
      document.body.appendChild(element);
      wrapperToCleanup = element;
    }

    const axe = await getAxe();
    const results = await runAxeSerialized(axe, element, finalOptions);
    const pass = results.violations.length === 0;

    if (pass) {
      return {
        pass: true,
        message: () =>
          "Expected element not to be accessible, but no accessibility violations were found.",
      };
    } else {
      const report = results.violations
        .map((violation, index) => {
          const nodeDetails = violation.nodes
            .map((node, nodeIdx) => {
              return `  ${nodeIdx + 1}) Target: ${node.target.join(", ")}\n     Snippet: ${node.html}\n     Fix: ${node.failureSummary}`;
            })
            .join("\n\n");

          return (
            `[Violation ${index + 1}] ID: ${violation.id} (${violation.impact})\n` +
            `Description: ${violation.description}\n` +
            `Help: ${violation.help} (${violation.helpUrl})\n` +
            `Offending Nodes:\n${nodeDetails}`
          );
        })
        .join("\n\n--------------------------------------------------\n\n");

      return {
        pass: false,
        message: () =>
          `Accessibility audit failed with ${results.violations.length} violation(s):\n\n${report}`,
      };
    }
  } catch (error) {
    return {
      pass: false,
      message: () => `Accessibility audit failed to run: ${error.message}`,
    };
  } finally {
    if (wrapperToCleanup && wrapperToCleanup.parentNode) {
      wrapperToCleanup.parentNode.removeChild(wrapperToCleanup);
    }
  }
}

export {
  UI_PACKAGE_ROOT,
  collectDefinedCssVars,
  contrastRatio,
  extractHtmlTagBlocks,
  extractScannableColorSegments,
  extractSfcTemplate,
  extractVarUsagesWithoutFallback,
  findHardcodedColorLiterals,
  hexToRgb,
  loadUiDesignTokens,
  parseCssBlockVars,
  parseRuleProps,
  relativeLuminance,
  resolveCssColorExpr,
  resolveVar,
  walkFiles,
} from "./src/testing/harmonyHelpers.js";
