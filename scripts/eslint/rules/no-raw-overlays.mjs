import path from "node:path";
import { isDisallowedRawDrawerOverlay } from "../../eslint-drawer-overlay-guard.mjs";
import { LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST } from "../allowlists/index.mjs";
import { getStaticAttrValue } from "../shared.mjs";

const overlayClassTokenRegex =
  /(?:^|[\s"'`[{])([a-z0-9_-]*(?:modal|drawer|dialog)-(?:overlay|backdrop|mask|bg)|overlay-backdrop)(?:$|[\s"'`\]}:,])/i;

function getElementOverlayClassToken(elementNode, sourceCode) {
  if (!elementNode?.startTag?.attributes) return null;
  for (const attr of elementNode.startTag.attributes) {
    const isStaticClass =
      !attr.directive &&
      attr.key?.type === "VIdentifier" &&
      attr.key.name === "class";
    const isDynamicClass =
      attr.directive &&
      attr.key?.type === "VDirectiveKey" &&
      attr.key.name?.name === "bind" &&
      attr.key.argument?.name === "class";
    if ((isStaticClass || isDynamicClass) && attr.value) {
      const rawVal = sourceCode.getText(attr.value);
      const match = rawVal.match(overlayClassTokenRegex);
      if (match) return match[1];
    }
  }
  return null;
}

const rawModalOverlayClassRegex =
  /(?:modal|dialog)-(?:overlay|backdrop|mask|bg)|overlay-backdrop/i;

export const noRawOverlaysRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow raw modal/drawer overlay divs, native dialog roles, and vuejs-accessibility backdrop suppressions outside packages/ui primitives.",
      category: "Accessibility",
    },
    messages: {
      noRawOverlay:
        'Raw overlay container "{{className}}" is prohibited. Migrate to ClinicalModal, ClinicalDrawer, or ClinicalPopover from "ui" (ADR-2545 / ADR-2653 / ADR-2674).',
      noRawDialogRole:
        'Native element with role="{{role}}" is prohibited outside packages/ui primitives. Migrate to ClinicalModal, ClinicalDrawer, or ClinicalPopover from "ui".',
      noBackdropSuppression:
        'Suppressing vuejs-accessibility rules on overlay/backdrop elements is prohibited. Migrate to ClinicalModal or ClinicalDrawer (or use role="presentation" on focus-trapped backdrops).',
    },
  },
  create(context) {
    const filename = (context.filename || context.getFilename() || "")
      .split(path.sep)
      .join("/");
    if (
      !filename.endsWith(".vue") ||
      filename.includes("/packages/ui/src/components/")
    ) {
      return {};
    }

    const parserServices =
      context.sourceCode?.parserServices || context.parserServices;
    if (!parserServices?.defineTemplateBodyVisitor) {
      return {};
    }

    const webSrcMarker = "/apps/web/src/";
    const webSrcIdx = filename.lastIndexOf(webSrcMarker);
    const relWebSrcPath =
      webSrcIdx >= 0 ? filename.slice(webSrcIdx + webSrcMarker.length) : null;

    const nativeOverlayElements = [];

    return parserServices.defineTemplateBodyVisitor(
      {
        VElement(node) {
          const rawTag = node.rawName || node.name;
          if (!["div", "section", "aside"].includes(rawTag)) return;

          const overlayClass = getElementOverlayClassToken(
            node,
            context.sourceCode
          );
          if (overlayClass) {
            nativeOverlayElements.push(node);

            const isAllowlistedLegacyWebModal =
              relWebSrcPath !== null &&
              rawModalOverlayClassRegex.test(overlayClass) &&
              !isDisallowedRawDrawerOverlay(filename, overlayClass) &&
              LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST.has(relWebSrcPath);

            if (!isAllowlistedLegacyWebModal) {
              context.report({
                node: node.startTag,
                messageId: "noRawOverlay",
                data: { className: overlayClass },
              });
              return;
            }
          }

          const staticRole = getStaticAttrValue(node, "role");
          if (staticRole === "dialog" || staticRole === "alertdialog") {
            nativeOverlayElements.push(node);
            context.report({
              node: node.startTag,
              messageId: "noRawDialogRole",
              data: { role: staticRole },
            });
          }
        },
      },
      {
        "Program:exit"(programNode) {
          const templateComments = programNode.templateBody?.comments || [];
          for (const comment of templateComments) {
            const text = comment.value || "";
            if (
              !/eslint-disable/.test(text) ||
              !/(?:vuejs-accessibility\/click-events-have-key-events|vuejs-accessibility\/no-static-element-interactions)/.test(
                text
              )
            ) {
              continue;
            }
            const commentEndLine = comment.loc.end.line;
            const targetsOverlay = nativeOverlayElements.some((el) => {
              const startLine = el.startTag.loc.start.line;
              return (
                startLine >= commentEndLine && startLine <= commentEndLine + 3
              );
            });
            if (targetsOverlay) {
              context.report({
                loc: comment.loc,
                messageId: "noBackdropSuppression",
              });
            }
          }
        },
      }
    );
  },
};
