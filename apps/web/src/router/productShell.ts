import { hasRequiredRole } from "../canvas/paletteScope";

export type CadenceStaffProduct =
  | "blueprint"
  | "folio"
  | "atlas"
  | "beacon"
  | "assure";

export type CadenceRootProduct = CadenceStaffProduct | "core";

export interface StaffProductDefinition {
  readonly id: CadenceStaffProduct;
  readonly label: string;
  readonly namespace: string;
  readonly defaultPath: string;
  readonly defaultRouteName: string;
  readonly accentToken: string;
  readonly description: string;
  readonly requiredRoles: readonly string[];
}

export const STAFF_PRODUCT_DEFINITIONS: readonly StaffProductDefinition[] =
  /* @__PURE__ */ Object.freeze([
    /* @__PURE__ */ Object.freeze({
      id: "blueprint" as const,
      label: "Blueprint",
      namespace: "/blueprint",
      defaultPath: "/blueprint/studies",
      defaultRouteName: "study",
      accentToken: "--color-cadence-blueprint",
      description: "Protocol and study design, USDM compilation, and amendments",
      requiredRoles: /* @__PURE__ */ Object.freeze([]),
    }),
    /* @__PURE__ */ Object.freeze({
      id: "folio" as const,
      label: "Folio",
      namespace: "/folio",
      defaultPath: "/folio/ecrf",
      defaultRouteName: "folio-ecrf",
      accentToken: "--color-cadence-folio",
      description: "Electronic data capture, eCRF, queries, SDV, and coding",
      requiredRoles: /* @__PURE__ */ Object.freeze([
        "site_investigator",
        "crc",
        "trial_coordinator",
        "data_manager",
        "sponsor_admin",
        "cra",
        "monitor",
        "sponsor_designer",
      ]),
    }),
    /* @__PURE__ */ Object.freeze({
      id: "atlas" as const,
      label: "Atlas",
      namespace: "/atlas",
      defaultPath: "/atlas/ctms",
      defaultRouteName: "atlas-ctms",
      accentToken: "--color-cadence-atlas",
      description: "Site activation, greenlight, monitoring, eTMF, and tickets",
      requiredRoles: /* @__PURE__ */ Object.freeze([
        "cra",
        "monitor",
        "data_manager",
        "sponsor_admin",
        "site_investigator",
        "crc",
        "trial_coordinator",
        "unblinded_statistician",
        "pharmacist",
        "auditor",
        "tmf_auditor",
      ]),
    }),
    /* @__PURE__ */ Object.freeze({
      id: "beacon" as const,
      label: "Beacon",
      namespace: "/beacon-admin",
      defaultPath: "/beacon-admin/icf-builder",
      defaultRouteName: "beacon-icf-builder",
      accentToken: "--color-cadence-beacon",
      description:
        "Informed consent authoring, decentralized visits, and lay summaries",
      requiredRoles: /* @__PURE__ */ Object.freeze([]),
    }),
    /* @__PURE__ */ Object.freeze({
      id: "assure" as const,
      label: "Assure",
      namespace: "/assure",
      defaultPath: "/assure/quality",
      defaultRouteName: "assure-quality",
      accentToken: "--color-cadence-assure",
      description:
        "Quality management, CAPA, SOP knowledge, and inspection readiness",
      requiredRoles: /* @__PURE__ */ Object.freeze([]),
    }),
  ]);

const VALID_ROOT_PRODUCTS = new Set<string>([
  "blueprint",
  "folio",
  "atlas",
  "beacon",
  "assure",
  "core",
]);

const PRODUCT_PATH_PREFIXES: readonly (readonly [string, CadenceStaffProduct])[] =
  [
    ["/blueprint", "blueprint"],
    ["/studies", "blueprint"],
    ["/mdr", "blueprint"],
    ["/digitization", "blueprint"],
    ["/folio", "folio"],
    ["/ecrf", "folio"],
    ["/rules", "folio"],
    ["/coding", "folio"],
    ["/observations", "folio"],
    ["/atlas", "atlas"],
    ["/ctms", "atlas"],
    ["/ssu", "atlas"],
    ["/etmf", "atlas"],
    ["/tickets", "atlas"],
    ["/beacon-admin", "beacon"],
    ["/icf-builder", "beacon"],
    ["/econsent-authoring", "beacon"],
    ["/dct", "beacon"],
    ["/lay-summaries", "beacon"],
    ["/assure", "assure"],
    ["/quality", "assure"],
    ["/knowledge", "assure"],
    ["/audit", "assure"],
  ];

function resolveStudyStageProduct(
  stageValue: unknown
): CadenceStaffProduct {
  const stage = String(stageValue || "")
    .trim()
    .toLowerCase();
  if (stage === "conduct") return "folio";
  if (stage === "start") return "atlas";
  return "blueprint";
}

function resolveMetaProduct(
  metaProduct: unknown,
  route: { name?: unknown; query?: Record<string, unknown> }
): CadenceRootProduct | null {
  if (typeof metaProduct !== "string" || !VALID_ROOT_PRODUCTS.has(metaProduct)) {
    return null;
  }
  if (metaProduct === "blueprint" && route.name === "study") {
    return resolveStudyStageProduct(route.query?.stage);
  }
  return metaProduct as CadenceRootProduct;
}

export function resolveProductFromRoute(
  route:
    | {
        path?: string;
        name?: unknown;
        meta?: Record<string, unknown>;
        query?: Record<string, unknown>;
      }
    | null
    | undefined
): CadenceRootProduct {
  if (!route) return "core";
  const fromMeta = resolveMetaProduct(route.meta?.product, route);
  if (fromMeta) return fromMeta;
  const path = typeof route.path === "string" ? route.path : "";
  if (path.startsWith("/blueprint/studies") || path.startsWith("/studies")) {
    return resolveStudyStageProduct(route.query?.stage);
  }
  const matched = PRODUCT_PATH_PREFIXES.find(([prefix]) =>
    path.startsWith(prefix)
  );
  return matched ? matched[1] : "core";
}

export interface ProductSwitcherItem {
  readonly id: string;
  readonly product: CadenceStaffProduct;
  readonly label: string;
  readonly to: string;
  readonly active: boolean;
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

function resolveAtlasBasePath(roles: readonly string[]): string {
  const canUseCtms = hasRequiredRole(roles, [
    "cra",
    "monitor",
    "data_manager",
    "sponsor_admin",
    "unblinded_statistician",
  ]);
  const isSiteOnly =
    !canUseCtms &&
    hasRequiredRole(roles, [
      "site_investigator",
      "crc",
      "trial_coordinator",
      "pharmacist",
    ]);
  return isSiteOnly ? "/atlas/ssu" : "/atlas/ctms";
}

function buildProductTargetPath(
  product: StaffProductDefinition,
  roles: readonly string[],
  scope: SwitcherScope
): string {
  if (product.id === "blueprint") return buildBlueprintPath(scope);
  if (product.id === "atlas") {
    return appendScopeQuery(resolveAtlasBasePath(roles), scope);
  }
  return appendScopeQuery(product.defaultPath, scope);
}

export function buildProductSwitcherItems(options: {
  roles: readonly string[];
  scope: {
    studyCode?: string;
    siteId?: string;
    subjectCode?: string;
    participantRef?: string;
  };
  activeProduct: CadenceRootProduct;
}): ProductSwitcherItem[] {
  const scope: SwitcherScope = {
    studyCode: (options.scope.studyCode || "").trim(),
    siteId: (options.scope.siteId || "").trim(),
    subjectCode: (options.scope.subjectCode || "").trim(),
    participantRef: (options.scope.participantRef || "").trim(),
  };

  return STAFF_PRODUCT_DEFINITIONS.filter(
    (product) =>
      product.requiredRoles.length === 0 ||
      hasRequiredRole(options.roles, product.requiredRoles)
  ).map((product) => ({
    id: `nav-product-${product.id}`,
    product: product.id,
    label: product.label,
    to: buildProductTargetPath(product, options.roles, scope),
    active: options.activeProduct === product.id,
  }));
}
