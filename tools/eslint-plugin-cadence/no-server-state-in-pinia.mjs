import { nodeName, rule } from "./ast.mjs";

const network =
  /(?:^|\/)(?:api|http|services\/gateway)(?:\/|$)|^(?:axios|openapi-fetch|ky|ofetch)$/;
const cache =
  /^(?:(?:clinical|server|remote|study|site|form|audit|patient|participant|subject|protocol)?(?:records|entities|rows|submissions|observations|forms|studies|sites|subjects|participants|patients|protocols|queries|auditEvents|enrollments|encounters|visits))(?:By\w+)?$/i;
const entityType =
  /^(?:(?:Clinical|Server)?(?:Record|Entity)|Study|Site|Subject|Participant|Patient|Observation|Enrollment|Protocol|Encounter|Visit|FormInstance|AuditEvent)(?:Dto|Response)?$/;

function isCollection(node) {
  switch (node?.type) {
    case "ArrayExpression":
    case "ObjectExpression":
    case "NewExpression":
      return true;
    case "Literal":
      return node.value === null;
    case "CallExpression":
      return (
        /^(?:ref|shallowRef|reactive|shallowReactive)$/.test(
          nodeName(node.callee) ?? ""
        ) &&
        (isCollection(node.arguments[0]) || node.typeArguments !== undefined)
      );
    default:
      return false;
  }
}

export const noServerStateInPinia = rule(
  "Keep server requests and clinical entity collections in TanStack Query. Pinia owns shared client preferences.",
  (context) => {
    const filename = context.filename.replaceAll("\\", "/");
    if (/\.(?:test|spec)\.[cm]?[jt]sx?$/.test(filename)) return {};
    const declaredStores = new Set();
    const storeFile = /(?:^|\/)stores?\/|Store\.[cm]?[jt]sx?$/.test(filename);
    const pending = [];
    let definesStore = false;
    const report = (node) => pending.push(node);

    return {
      ImportDeclaration(node) {
        const source = node.source.value;
        if (source === "pinia") {
          for (const specifier of node.specifiers) {
            if (nodeName(specifier.imported) === "defineStore") {
              declaredStores.add(specifier.local.name);
              definesStore = true;
            }
            if (specifier.type === "ImportNamespaceSpecifier")
              definesStore = true;
          }
        }
        if (network.test(source) || source === "@tanstack/vue-query")
          report(node);
      },
      ImportExpression(node) {
        if (network.test(nodeName(node.source) ?? "")) report(node);
      },
      CallExpression(node) {
        const name = nodeName(node.callee) ?? "";
        if (name === "defineStore" || declaredStores.has(name))
          definesStore = true;
        if (
          /^(?:fetch|useFetch|useQuery|useMutation|axios|createApiClient|apiClient|\$fetch)$/.test(
            name
          )
        ) {
          report(node);
        }
        if (
          node.callee.type === "MemberExpression" &&
          /^(?:api|apiClient|axios|http|httpClient)$/.test(
            nodeName(node.callee.object) ?? ""
          )
        ) {
          report(node);
        }
      },
      VariableDeclarator(node) {
        if (cache.test(nodeName(node.id) ?? "") && isCollection(node.init))
          report(node);
      },
      Property(node) {
        if (cache.test(nodeName(node.key) ?? "") && isCollection(node.value))
          report(node);
      },
      TSArrayType(node) {
        if (
          node.elementType.type === "TSTypeReference" &&
          entityType.test(nodeName(node.elementType.typeName) ?? "")
        )
          report(node);
      },
      TSTypeReference(node) {
        if (
          /^(?:Array|ReadonlyArray|Set|Map|Record)$/.test(
            nodeName(node.typeName) ?? ""
          ) &&
          node.typeArguments?.params.some(
            (child) =>
              child.type === "TSTypeReference" &&
              entityType.test(nodeName(child.typeName) ?? "")
          )
        )
          report(node);
      },
      "Program:exit"() {
        if (storeFile || definesStore) {
          for (const node of pending)
            context.report({ node, messageId: "forbidden" });
        }
      },
    };
  }
);
