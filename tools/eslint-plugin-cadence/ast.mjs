export function nodeName(node) {
  if (node?.type === "Identifier") return node.name;
  if (node?.type === "Literal" && typeof node.value === "string") {
    return node.value;
  }
  if (node?.type === "MemberExpression") return nodeName(node.property);
  return undefined;
}

export function rule(message, create) {
  return {
    meta: { type: "problem", schema: [], messages: { forbidden: message } },
    create,
  };
}
