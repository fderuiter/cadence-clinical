import { rule } from "./ast.mjs";

const controls = new Set(["input", "select", "textarea"]);

export const noUnapprovedFormControl = rule(
  "Use a Clinical field primitive from ui/clinical for data entry.",
  (context) => {
    if (
      !/(?:^|\/)apps\/web\/src\/modules\//.test(
        context.filename.replaceAll("\\", "/")
      )
    )
      return {};

    const report = (node) => context.report({ node, messageId: "forbidden" });
    const scriptVisitors = {
      CallExpression(node) {
        const [tag] = node.arguments;
        if (node.callee.name === "h" && controls.has(tag?.value)) report(node);
      },
      JSXOpeningElement(node) {
        if (controls.has(node.name.name)) report(node);
      },
    };
    return (
      context.sourceCode.parserServices.defineTemplateBodyVisitor?.(
        {
          VElement(node) {
            const staticTag = node.startTag.attributes.find(
              (attr) => !attr.directive && attr.key.name === "is"
            )?.value?.value;
            const dynamicTag = node.startTag.attributes.find(
              (attr) =>
                attr.directive &&
                attr.key.name.name === "bind" &&
                attr.key.argument?.name === "is"
            )?.value?.expression?.value;
            if (
              controls.has(node.name) ||
              controls.has(staticTag) ||
              controls.has(dynamicTag)
            )
              report(node.startTag);
          },
        },
        scriptVisitors
      ) ?? scriptVisitors
    );
  }
);
