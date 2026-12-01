import path from "node:path";
import {
  getStaticAttrValue,
  offsetToLoc,
  stripCssCommentsPreservingNewlines,
  walkCssRuleBlocks,
} from "../shared.mjs";

const panYDeclRegex = /\btouch-action\s*:\s*pan-y\b/gi;
const BLOCKED_TOUCH_PREVENT_EVENTS = new Set([
  "touchstart",
  "touchmove",
  "touchend",
]);

function isTestFilePath(filename) {
  return (
    filename.includes("/tests/") ||
    /\.(?:test|spec)\.[a-z0-9]+$/i.test(filename)
  );
}

function findPanYDeclarationsInCss(cssText) {
  const violations = [];
  walkCssRuleBlocks(cssText, ({ rawSelectorText, bodyStart, body }) => {
    for (const match of body.matchAll(panYDeclRegex)) {
      violations.push({
        offset: bodyStart + match.index,
        selector: rawSelectorText.replace(/\s+/g, " ").trim(),
        declaration: match[0].trim(),
      });
    }
  });
  return violations;
}

export const noPointerScrollTrapsRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Ban unguarded @dblclick interactions, @touch*.prevent scroll-blocking listeners, and ancestor touch-action: pan-y CSS declarations that block horizontal scrolling or 200% pinch-zoom.",
      category: "Accessibility",
    },
    schema: [],
    messages: {
      unguardedDblclick:
        'Avoid unguarded @dblclick on <{{tag}}>. Coarse-pointer touch and keyboard users cannot reliably trigger double-click; provide an explicit >= 44px single-tap button and Enter/Space keyboard action, or set data-allow-dblclick-shortcut="true" only when a single-tap/keyboard equivalent is co-located (WCAG 2.2 SC 2.1.1 / SC 2.5.7).',
      touchPreventDefault:
        'Avoid @{{eventName}}.prevent on <{{tag}}>. Preventing default on raw touch events blocks vertical page scrolling; route gestures through shared usePointerSurface from "ui" with mode-scoped touch-action.',
      ancestorTouchActionPanY:
        'Avoid "{{declaration}}" on "{{target}}". Restricting touch-action to pan-y on scroll containers or drawers blocks horizontal table/code scrolling and 200% pinch-zoom; bind mode-scoped touch-action directly on the interactive surface via usePointerSurface.',
    },
  },
  create(context) {
    const filename = (context.filename || context.getFilename() || "")
      .split(path.sep)
      .join("/");

    if (isTestFilePath(filename)) {
      return {};
    }

    const sourceText = context.sourceCode.getText();

    if (filename.endsWith(".css")) {
      return {
        Program() {
          const cleanCss = stripCssCommentsPreservingNewlines(sourceText);
          for (const v of findPanYDeclarationsInCss(cleanCss)) {
            context.report({
              loc: offsetToLoc(sourceText, v.offset),
              messageId: "ancestorTouchActionPanY",
              data: {
                target: v.selector,
                declaration: v.declaration,
              },
            });
          }
        },
      };
    }

    if (filename.endsWith(".vue")) {
      const styleBlockCheck = {
        "Program:exit"() {
          for (const styleMatch of sourceText.matchAll(
            /(<style\b[^>]*>)([\s\S]*?)<\/style>/gi
          )) {
            const contentStart = styleMatch.index + styleMatch[1].length;
            const cleanCss = stripCssCommentsPreservingNewlines(styleMatch[2]);
            for (const v of findPanYDeclarationsInCss(cleanCss)) {
              context.report({
                loc: offsetToLoc(sourceText, contentStart + v.offset),
                messageId: "ancestorTouchActionPanY",
                data: {
                  target: v.selector,
                  declaration: v.declaration,
                },
              });
            }
          }
        },
      };

      const parserServices =
        context.sourceCode?.parserServices || context.parserServices;
      if (!parserServices?.defineTemplateBodyVisitor) {
        return styleBlockCheck;
      }

      return parserServices.defineTemplateBodyVisitor(
        {
          VElement(node) {
            const tag = node.rawName || node.name || "element";
            const allowDblclickShortcut =
              getStaticAttrValue(node, "data-allow-dblclick-shortcut") ===
              "true";

            for (const attr of node.startTag?.attributes || []) {
              if (
                !attr.directive &&
                attr.key?.type === "VIdentifier" &&
                attr.key.name === "style" &&
                typeof attr.value?.value === "string"
              ) {
                for (const match of attr.value.value.matchAll(panYDeclRegex)) {
                  context.report({
                    node: attr.value,
                    messageId: "ancestorTouchActionPanY",
                    data: {
                      target: `<${tag} style>`,
                      declaration: match[0].trim(),
                    },
                  });
                }
              }

              if (
                attr.directive &&
                attr.key?.type === "VDirectiveKey" &&
                attr.key.name?.name === "on" &&
                attr.key.argument?.type === "VIdentifier"
              ) {
                const eventName = attr.key.argument.name;
                if (eventName === "dblclick" && !allowDblclickShortcut) {
                  context.report({
                    node: attr,
                    messageId: "unguardedDblclick",
                    data: { tag },
                  });
                }

                if (BLOCKED_TOUCH_PREVENT_EVENTS.has(eventName)) {
                  const hasPreventModifier = (attr.key.modifiers || []).some(
                    (mod) => mod?.name === "prevent"
                  );
                  if (hasPreventModifier) {
                    context.report({
                      node: attr,
                      messageId: "touchPreventDefault",
                      data: { eventName, tag },
                    });
                  }
                }
              }
            }
          },
        },
        styleBlockCheck
      );
    }

    return {};
  },
};
