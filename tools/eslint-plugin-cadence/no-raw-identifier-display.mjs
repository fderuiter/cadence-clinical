import { nodeName, rule } from "./ast.mjs";

const technicalSlots = new Set(["technical-id", "technical-details"]);
const rawName =
  /^(?:id|uuid|guid|tableName|dbTable|databaseTable|subjectId|participantId|patientId|studyId|siteId|observationId|entityId|recordId|protocolId|enrollmentId|encounterId|visitId|formInstanceId|auditId)$/i;
const uuid = /\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b/i;
const rawTable =
  /^(?:core|blueprint|folio|atlas|beacon|assure|allocate|vigil|lens|public)\.[a-z][\w_]*$/i;

function isApproved(node) {
  for (let ancestor = node.parent; ancestor; ancestor = ancestor.parent) {
    if (
      ancestor.type === "JSXElement" &&
      ancestor.openingElement.name.name === "EntityLink"
    )
      return true;
    if (ancestor.type !== "VElement") continue;
    if (ancestor.name === "entitylink" || ancestor.name === "entity-link")
      return true;
    const { attributes } = ancestor.startTag;
    if (
      ancestor.name === "template" &&
      attributes.some(
        (attr) =>
          attr.directive &&
          attr.key.name.name === "slot" &&
          technicalSlots.has(attr.key.argument?.name)
      )
    )
      return true;
    if (
      ancestor.name === "slot" &&
      attributes.some(
        (attr) =>
          !attr.directive &&
          attr.key.name === "name" &&
          technicalSlots.has(attr.value?.value)
      )
    )
      return true;
  }
  return false;
}

function isRawLiteral(value) {
  return (
    typeof value === "string" && (uuid.test(value) || rawTable.test(value))
  );
}

const wrappers = new Set([
  "ChainExpression",
  "TSAsExpression",
  "TSNonNullExpression",
]);

function rendersRawIdentifier(expression) {
  if (wrappers.has(expression.type))
    return rendersRawIdentifier(expression.expression);
  switch (expression.type) {
    case "TemplateLiteral":
      return (
        expression.expressions.some(rendersRawIdentifier) ||
        expression.quasis.some((part) => isRawLiteral(part.value.cooked))
      );
    case "BinaryExpression":
      return (
        expression.operator === "+" &&
        [expression.left, expression.right].some(rendersRawIdentifier)
      );
    case "ConditionalExpression":
      return [expression.consequent, expression.alternate].some(
        rendersRawIdentifier
      );
    case "LogicalExpression":
      return (
        rendersRawIdentifier(expression.right) ||
        (expression.operator !== "&&" && rendersRawIdentifier(expression.left))
      );
    default:
      return (
        isRawLiteral(expression.value) ||
        rawName.test(nodeName(expression) ?? "")
      );
  }
}

function isVisibleExpression(node) {
  const parent = node.parent;
  if (parent.type !== "VExpressionContainer") return true;
  if (parent.parent.type !== "VAttribute") return true;
  const { key } = parent.parent;
  return (
    key.name.name === "text" ||
    (key.name.name === "bind" &&
      ["title", "alt", "aria-label", "aria-description"].includes(
        key.argument?.name
      ))
  );
}

export const noRawIdentifierDisplay = rule(
  "Show a clinical label or EntityLink. Use a named technical slot when an identifier is required.",
  (context) => {
    const report = (node) => {
      if (!isApproved(node)) context.report({ node, messageId: "forbidden" });
    };
    const script = {
      JSXExpressionContainer(node) {
        if (
          node.parent.type !== "JSXAttribute" &&
          rendersRawIdentifier(node.expression)
        )
          report(node.expression);
      },
      JSXText(node) {
        if (isRawLiteral(node.value.trim())) report(node);
      },
    };
    return (
      context.sourceCode.parserServices.defineTemplateBodyVisitor?.(
        {
          VText(node) {
            if (isRawLiteral(node.value.trim())) report(node);
          },
          VAttribute(node) {
            if (
              !node.directive &&
              ["title", "alt", "aria-label", "aria-description"].includes(
                node.key.name
              ) &&
              isRawLiteral(node.value?.value)
            )
              report(node);
          },
          VExpressionContainer(node) {
            if (!node.expression || !isVisibleExpression(node.expression))
              return;
            if (rendersRawIdentifier(node.expression)) report(node.expression);
          },
        },
        script
      ) ?? script
    );
  }
);
