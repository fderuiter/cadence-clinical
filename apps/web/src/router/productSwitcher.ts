import {
  STAFF_PRODUCT_DEFINITIONS,
  type AdmittedDestinationDeclaration,
  type CadenceRootProduct,
  type CadenceStaffProduct,
  type ProductSwitcherItem,
} from "./workspaceRoles";

export interface ProductLandingResolver {
  resolveProductLanding(
    product: CadenceStaffProduct,
    roles: readonly string[]
  ): AdmittedDestinationDeclaration | null;
}

interface SwitcherScope {
  studyCode: string;
  siteId: string;
  subjectCode: string;
  participantRef: string;
}

function appendScopeQuery(basePath: string, scope: SwitcherScope): string {
  const params = new URLSearchParams();
  if (scope.studyCode) params.set("studyId", scope.studyCode);
  if (scope.siteId) params.set("siteId", scope.siteId);
  if (scope.subjectCode) params.set("subjectId", scope.subjectCode);
  const query = params.toString();
  return query ? `${basePath}?${query}` : basePath;
}

function buildBlueprintPath(scope: SwitcherScope): string {
  const base = scope.studyCode
    ? `/blueprint/studies/${encodeURIComponent(scope.studyCode)}`
    : "/blueprint/studies";
  const params = new URLSearchParams();
  if (scope.siteId) params.set("site", scope.siteId);
  const participant = scope.participantRef || scope.subjectCode;
  if (participant) params.set("participant", participant);
  const query = params.toString();
  return query ? `${base}?${query}` : base;
}

export function buildProductSwitcherItemsFromRegistry(
  registry: ProductLandingResolver,
  options: {
    roles: readonly string[];
    scope: {
      studyCode?: string;
      siteId?: string;
      subjectCode?: string;
      participantRef?: string;
    };
    activeProduct: CadenceRootProduct;
  }
): ProductSwitcherItem[] {
  const scope: SwitcherScope = {
    studyCode: (options.scope.studyCode || "").trim(),
    siteId: (options.scope.siteId || "").trim(),
    subjectCode: (options.scope.subjectCode || "").trim(),
    participantRef: (options.scope.participantRef || "").trim(),
  };

  const items: ProductSwitcherItem[] = [];
  for (const product of STAFF_PRODUCT_DEFINITIONS) {
    const landing = registry.resolveProductLanding(product.id, options.roles);
    if (!landing) continue;
    const targetPath =
      product.id === "blueprint"
        ? buildBlueprintPath(scope)
        : appendScopeQuery(landing.path, scope);
    items.push({
      id: `nav-product-${product.id}`,
      product: product.id,
      label: product.label,
      to: targetPath,
      active: options.activeProduct === product.id,
    });
  }
  return items;
}
