export const noUnguardedFragmentLinks = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow raw <a href='#...'> fragment links without @click.prevent; use ClinicalAnchorLink from ui instead.",
    },
    schema: [],
    messages: {
      useClinicalAnchorLink:
        "Raw fragment link <a href='#...'> breaks hash-history routing and sticky-chrome focus handoff. Use <ClinicalAnchorLink> from 'ui' (or guard with @click.prevent and handoffFocus).",
    },
  },
  create(context) {
    const filename = context.filename || context.getFilename?.() || "";
    if (filename.endsWith("ClinicalAnchorLink.vue")) {
      return {};
    }
    return {
      Program() {
        const templateBody = context.sourceCode?.ast?.templateBody;
        if (!templateBody) return;
        function visit(node) {
          if (!node || typeof node !== "object") return;
          if (node.type === "VElement" && node.rawName === "a") {
            const attrs = node.startTag?.attributes || [];
            const hasFragmentHref = attrs.some((attr) => {
              if (!attr.directive && attr.key?.name === "href") {
                return (
                  typeof attr.value?.value === "string" &&
                  attr.value.value.startsWith("#")
                );
              }
              if (
                attr.directive &&
                attr.key?.name?.name === "bind" &&
                attr.key?.argument?.name === "href" &&
                attr.value?.expression?.type === "Literal"
              ) {
                return (
                  typeof attr.value.expression.value === "string" &&
                  attr.value.expression.value.startsWith("#")
                );
              }
              return false;
            });
            const hasClickPrevent = attrs.some(
              (attr) =>
                attr.directive &&
                attr.key?.name?.name === "on" &&
                attr.key?.argument?.name === "click" &&
                Array.isArray(attr.key?.modifiers) &&
                attr.key.modifiers.some((m) => (m?.name || m) === "prevent")
            );
            if (hasFragmentHref && !hasClickPrevent) {
              context.report({
                node: node.startTag,
                messageId: "useClinicalAnchorLink",
              });
            }
          }
          if (Array.isArray(node.children)) {
            for (const child of node.children) visit(child);
          }
        }
        visit(templateBody);
      },
    };
  },
};

export const consistentHeadingHierarchy = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow skipped heading level increments (e.g. h1 -> h3, h2 -> h4, h3 -> h5) within Vue SFC templates.",
    },
    schema: [],
    messages: {
      skippedHeadingLevel:
        "Skipped heading level from <{{prev}}> to <{{current}}> (expected <{{expected}}> or higher-level section heading).",
    },
  },
  create(context) {
    return {
      Program() {
        const templateBody = context.sourceCode?.ast?.templateBody;
        if (!templateBody) return;
        let prevLevel = null;
        function visit(node) {
          if (!node || typeof node !== "object") return;
          if (node.type === "VElement" && /^h[1-6]$/.test(node.rawName)) {
            const level = Number(node.rawName.slice(1));
            if (prevLevel !== null && level > prevLevel + 1) {
              context.report({
                node: node.startTag,
                messageId: "skippedHeadingLevel",
                data: {
                  prev: "h" + prevLevel,
                  current: node.rawName,
                  expected: "h" + (prevLevel + 1),
                },
              });
            }
            prevLevel = level;
          }
          if (Array.isArray(node.children)) {
            for (const child of node.children) visit(child);
          }
        }
        visit(templateBody);
      },
    };
  },
};
