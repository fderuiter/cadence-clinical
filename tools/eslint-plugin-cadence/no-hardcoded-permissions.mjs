import { nodeName, rule } from "./ast.mjs";

const role = /(?:^|[_-])roles?(?:name|code|id)?s?$/i;
const camelCaseRole = /Roles?(?:Name|Code|Id)?s?$/;
const roleCheck =
  /^(?:has(?:Any|All)?Roles?|isInRole|requireRoles?|checkRoles?)$/i;
const equality = new Set(["===", "!==", "==", "!="]);

function isRole(node) {
  const name = nodeName(node);
  return name !== undefined && (role.test(name) || camelCaseRole.test(name));
}

function containsLiteral(node) {
  return (
    (node.type === "Literal" && typeof node.value === "string") ||
    (node.type === "TemplateLiteral" && node.expressions.length === 0) ||
    (node.type === "ArrayExpression" &&
      node.elements.some((element) => element && containsLiteral(element)))
  );
}

export const noHardcodedPermissions = rule(
  "Use capability grants issued by the backend to govern this action.",
  (context) => {
    const report = (node) => context.report({ node, messageId: "forbidden" });
    const visitors = {
      BinaryExpression(node) {
        if (!equality.has(node.operator)) return;
        if (
          (isRole(node.left) && containsLiteral(node.right)) ||
          (isRole(node.right) && containsLiteral(node.left))
        )
          report(node);
      },
      CallExpression(node) {
        const name = nodeName(node.callee);
        if (roleCheck.test(name ?? "")) {
          report(node);
          return;
        }
        if (node.callee.type !== "MemberExpression") return;
        if (name === "includes" || name === "has") {
          const [argument] = node.arguments;
          if (!argument) return;
          if (
            (isRole(node.callee.object) && containsLiteral(argument)) ||
            (containsLiteral(node.callee.object) && isRole(argument))
          )
            report(node);
        }
      },
      SwitchCase(node) {
        if (
          node.test &&
          isRole(node.parent.discriminant) &&
          containsLiteral(node.test)
        ) {
          report(node);
        }
      },
    };
    return (
      context.sourceCode.parserServices.defineTemplateBodyVisitor?.(
        visitors,
        visitors
      ) ?? visitors
    );
  }
);
