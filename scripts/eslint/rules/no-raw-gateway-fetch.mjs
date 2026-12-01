/**
 * Forbids direct `fetch(...)`, `window.fetch(...)`, and `globalThis.fetch(...)`
 * calls inside web views, components, composables, and Pinia stores so every
 * outbound gateway request flows through `apps/web/src/api/`.
 */

function isShadowedIdentifier(context, node, name) {
  const sourceCode = context.sourceCode ?? context.getSourceCode?.();
  if (!sourceCode || typeof sourceCode.getScope !== "function") {
    return false;
  }
  let scope = sourceCode.getScope(node);
  while (scope) {
    if (
      scope.type !== "global" &&
      scope.variables?.some((variable) => variable.name === name)
    ) {
      return true;
    }
    scope = scope.upper;
  }
  return false;
}

export const noRawGatewayFetchRule = {
  meta: {
    type: "problem",
    docs: {
      description:
        "Disallow direct fetch() calls outside apps/web/src/api/; route gateway traffic through typed API slices or requestGateway* helpers.",
    },
    schema: [],
    messages: {
      noRawGatewayFetch:
        "Direct '{{callee}}' calls are forbidden outside apps/web/src/api/. Route requests through a typed OpenAPI slice or requestGatewayJson / requestGatewayStream.",
    },
  },
  create(context) {
    return {
      CallExpression(node) {
        const { callee } = node;
        if (
          callee.type === "Identifier" &&
          callee.name === "fetch" &&
          !isShadowedIdentifier(context, node, "fetch")
        ) {
          context.report({
            node,
            messageId: "noRawGatewayFetch",
            data: { callee: "fetch" },
          });
          return;
        }
        if (
          callee.type === "MemberExpression" &&
          !callee.computed &&
          callee.property.type === "Identifier" &&
          callee.property.name === "fetch" &&
          callee.object.type === "Identifier" &&
          (callee.object.name === "window" ||
            callee.object.name === "globalThis") &&
          !isShadowedIdentifier(context, node, callee.object.name)
        ) {
          context.report({
            node,
            messageId: "noRawGatewayFetch",
            data: { callee: `${callee.object.name}.fetch` },
          });
        }
      },
    };
  },
};
