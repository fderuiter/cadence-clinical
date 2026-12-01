import path from "node:path";
import { LEGACY_CONDITIONAL_LIVE_REGION_ALLOWLIST } from "../allowlists/index.mjs";
import {
  extractClassNamesFromJsExpr,
  extractStaticExpressionStrings,
  getStaticAttrValue,
} from "../shared.mjs";

function normalizeRepoRelativePath(filename) {
  const normalized = String(filename || "")
    .split(path.sep)
    .join("/");
  for (const prefix of [
    "packages/ui/src/",
    "apps/web/src/",
    "apps/subject-portal/src/",
  ]) {
    const idx = normalized.lastIndexOf(`/${prefix}`);
    if (idx >= 0) {
      return normalized.slice(idx + 1);
    }
    if (normalized.startsWith(prefix)) {
      return normalized;
    }
  }
  return normalized;
}

function isTestFixtureFile(filename) {
  const normalized = String(filename || "")
    .split(path.sep)
    .join("/");
  return (
    normalized.includes("/tests/") ||
    /\.(?:test|spec)\.[a-z]+$/i.test(normalized)
  );
}

function getBoundAttrNode(elementNode, attrName) {
  return (elementNode?.startTag?.attributes || []).find(
    (attr) =>
      attr.directive &&
      attr.key?.type === "VDirectiveKey" &&
      attr.key.name?.name === "bind" &&
      attr.key.argument?.name === attrName
  );
}

function collectCandidateAttrTokens(elementNode, attrName, sourceCode) {
  const values = new Set();
  const staticVal = getStaticAttrValue(elementNode, attrName);
  if (staticVal !== null) {
    values.add(staticVal.trim());
  }
  const boundAttr = getBoundAttrNode(elementNode, attrName);
  if (boundAttr?.value?.expression) {
    const extracted = extractStaticExpressionStrings(
      boundAttr.value.expression
    );
    for (const str of extracted.strings) {
      if (str) values.add(str.trim());
    }
    if (!extracted.allLiteral && sourceCode) {
      const raw = sourceCode.getText(boundAttr.value.expression);
      for (const match of raw.matchAll(
        /['"`](status|alert|polite|assertive|off)['"`]/g
      )) {
        values.add(match[1]);
      }
    }
  }
  return values;
}

function walkTemplateElements(context, visitElement) {
  const filename = context.filename || context.getFilename?.() || "";
  if (!filename.endsWith(".vue") || isTestFixtureFile(filename)) {
    return {};
  }
  return {
    Program() {
      const templateBody = context.sourceCode?.ast?.templateBody;
      if (!templateBody) return;
      function visit(node) {
        if (!node || typeof node !== "object") return;
        if (node.type === "VElement") {
          visitElement(node, filename);
        }
        if (Array.isArray(node.children)) {
          for (const child of node.children) visit(child);
        }
      }
      visit(templateBody);
    },
  };
}

export const noConflictingLiveRegionRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        'Disallow conflicting ARIA live-region politeness overrides such as role="alert" with aria-live="polite"/"off" or role="status" with aria-live="assertive" (WCAG 2.2 SC 4.1.3, W3C ARIA19, W3C ARIA22).',
      category: "Accessibility",
    },
    schema: [],
    messages: {
      conflictingAlertPolite:
        'Conflicting live region: role="alert" carries implicit aria-live="assertive" and MUST NOT be downgraded with aria-live="{{ariaLive}}" (WCAG 2.2 SC 4.1.3 / W3C ARIA19). Use ClinicalLiveRegion from "ui" or remove the conflicting aria-live override.',
      conflictingStatusAssertive:
        'Conflicting live region: role="status" carries implicit aria-live="polite" and MUST NOT be paired with aria-live="assertive" (WCAG 2.2 SC 4.1.3 / W3C ARIA22). Use role="alert" or ClinicalLiveRegion with politeness="assertive" for assertive errors.',
    },
  },
  create(context) {
    return walkTemplateElements(context, (node) => {
      const roles = collectCandidateAttrTokens(
        node,
        "role",
        context.sourceCode
      );
      const ariaLives = collectCandidateAttrTokens(
        node,
        "aria-live",
        context.sourceCode
      );
      if (roles.size === 0 || ariaLives.size === 0) return;

      const staticRole = getStaticAttrValue(node, "role");
      const staticAriaLive = getStaticAttrValue(node, "aria-live");

      if (
        (staticRole === "alert" || (roles.has("alert") && roles.size === 1)) &&
        (ariaLives.has("polite") || ariaLives.has("off"))
      ) {
        const offending = ariaLives.has("polite") ? "polite" : "off";
        context.report({
          node: node.startTag,
          messageId: "conflictingAlertPolite",
          data: { ariaLive: offending },
        });
        return;
      }

      if (staticAriaLive === "polite" || staticAriaLive === "off") {
        if (roles.has("alert")) {
          context.report({
            node: node.startTag,
            messageId: "conflictingAlertPolite",
            data: { ariaLive: staticAriaLive },
          });
          return;
        }
      }

      if (
        ((staticRole === "status" ||
          (roles.has("status") && roles.size === 1)) &&
          ariaLives.has("assertive")) ||
        (staticAriaLive === "assertive" && roles.has("status"))
      ) {
        context.report({
          node: node.startTag,
          messageId: "conflictingStatusAssertive",
        });
      }
    });
  },
};

const ERROR_ID_OR_TESTID_REGEX =
  /(?:^|[-_`'"])(?:validation-error|error|failure)(?:[-_`'"]|$)/i;
const ERROR_CLASS_TOKEN_REGEX =
  /(?:^|[-_])(?:validation-error|error-banner|error-alert|error-msg|error-message|error-box|error-state|inline-error|form-error|banner-error|load-error|alert-error)(?:$|[-_])|(?:^|[-_])[a-z0-9]+-error$/i;
const ERROR_CONDITION_IDENT_REGEX =
  /^(?:error|loadError|errorMessage|localError|modalError|validationError|publishError|resetError|actionError|saveError|submitError)$/;

function detectErrorSemanticsOnStatusElement(node, sourceCode) {
  for (const attrName of ["id", "data-testid"]) {
    const staticVal = getStaticAttrValue(node, attrName);
    if (staticVal && ERROR_ID_OR_TESTID_REGEX.test(staticVal)) {
      return `${attrName}="${staticVal}"`;
    }
    const boundAttr = getBoundAttrNode(node, attrName);
    if (boundAttr?.value && sourceCode) {
      const raw = sourceCode.getText(boundAttr.value);
      if (ERROR_ID_OR_TESTID_REGEX.test(raw)) {
        return `:${attrName}=${raw}`;
      }
    }
  }

  const classTokens = new Set();
  const staticClass = getStaticAttrValue(node, "class");
  if (staticClass) {
    for (const token of staticClass.split(/\s+/)) {
      if (token) classTokens.add(token);
    }
  }
  const boundClass = getBoundAttrNode(node, "class");
  if (boundClass?.value?.expression) {
    extractClassNamesFromJsExpr(boundClass.value.expression, classTokens);
  }
  for (const token of classTokens) {
    if (ERROR_CLASS_TOKEN_REGEX.test(token)) {
      return `class="${token}"`;
    }
  }

  for (const attr of node.startTag?.attributes || []) {
    if (
      attr.directive &&
      attr.key?.type === "VDirectiveKey" &&
      ["if", "else-if", "show"].includes(attr.key.name?.name) &&
      attr.value?.expression?.type === "Identifier" &&
      ERROR_CONDITION_IDENT_REGEX.test(attr.value.expression.name)
    ) {
      return `v-${attr.key.name.name}="${attr.value.expression.name}"`;
    }
  }

  return null;
}

export const noStatusRoleOnErrorBannerRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        'Disallow role="status" on validation errors and error/failure banners; error feedback must use role="alert" or ClinicalLiveRegion with politeness="assertive" (WCAG 2.2 SC 4.1.3 / W3C ARIA19).',
      category: "Accessibility",
    },
    schema: [],
    messages: {
      noStatusOnError:
        'Error or validation banner ({{indicator}}) uses role="status" instead of assertive role="alert" (WCAG 2.2 SC 4.1.3 / W3C ARIA19). Use ClinicalLiveRegion with politeness="assertive" or ModalErrorAlert from "ui", or switch to a persistent role="alert" container.',
    },
  },
  create(context) {
    return walkTemplateElements(context, (node) => {
      const roles = collectCandidateAttrTokens(
        node,
        "role",
        context.sourceCode
      );
      if (!roles.has("status") || roles.has("alert")) return;

      const indicator = detectErrorSemanticsOnStatusElement(
        node,
        context.sourceCode
      );
      if (indicator) {
        context.report({
          node: node.startTag,
          messageId: "noStatusOnError",
          data: { indicator },
        });
      }
    });
  },
};

export const noConditionalLiveRegionMountRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        'Disallow v-if / v-else-if / v-else directly on ARIA live-region elements (role="status", role="alert", aria-live="polite", aria-live="assertive") because dynamically inserted live containers fail to announce reliably across AT/browser combinations (WCAG 2.2 SC 4.1.3 / W3C F103).',
      category: "Accessibility",
    },
    schema: [],
    messages: {
      noConditionalLiveRegionMount:
        'Conditional directive "{{directive}}" is attached directly to an ARIA live region ({{liveAttr}}). Dynamically mounted live regions fail WCAG 2.2 SC 4.1.3 (W3C F103). Use <ClinicalLiveRegion> from "ui" or keep the outer role="status" / role="alert" host unconditionally mounted in the DOM and toggle inner content instead.',
    },
  },
  create(context) {
    return walkTemplateElements(context, (node, filename) => {
      const relPath = normalizeRepoRelativePath(filename);
      if (LEGACY_CONDITIONAL_LIVE_REGION_ALLOWLIST.has(relPath)) {
        return;
      }

      const condDir = (node.startTag?.attributes || []).find(
        (attr) =>
          attr.directive &&
          attr.key?.type === "VDirectiveKey" &&
          ["if", "else-if", "else"].includes(attr.key.name?.name)
      );
      if (!condDir) return;

      const roles = collectCandidateAttrTokens(
        node,
        "role",
        context.sourceCode
      );
      const ariaLives = collectCandidateAttrTokens(
        node,
        "aria-live",
        context.sourceCode
      );

      let liveAttr = null;
      if (roles.has("alert")) liveAttr = 'role="alert"';
      else if (roles.has("status")) liveAttr = 'role="status"';
      else if (ariaLives.has("assertive")) liveAttr = 'aria-live="assertive"';
      else if (ariaLives.has("polite")) liveAttr = 'aria-live="polite"';

      if (!liveAttr) return;

      context.report({
        node: node.startTag,
        messageId: "noConditionalLiveRegionMount",
        data: {
          directive: `v-${condDir.key.name.name}`,
          liveAttr,
        },
      });
    });
  },
};
