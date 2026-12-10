import {
  AUDIT_ROLES,
  CLINICAL_OPERATIONS_ROLES,
  CTMS_ROUTE_ROLES,
  DATA_GOVERNANCE_ROLES,
  DESIGNER_ADMIN_ROLES,
  ECRF_ROUTE_ROLES,
  ETMF_ROUTE_ROLES,
  EXPORT_ROUTE_ROLES,
  OBSERVATION_ROUTE_ROLES,
  QUALITY_ROLES,
  SSU_ROUTE_ROLES,
  STUDY_CLOSEOUT_READ_ROLES,
  type AdmittedDestinationDeclaration,
  type CadenceRootProduct,
  type CadenceStaffProduct,
} from "./workspaceRoles";

type DeclSeed = readonly [
  order: number,
  key: string,
  path: string,
  product: CadenceRootProduct,
  roles?: readonly string[],
  requiresI18n?: boolean,
];

function buildDecl([
  order,
  key,
  path,
  product,
  roles = [],
  requiresI18n = false,
]: DeclSeed): AdmittedDestinationDeclaration {
  return Object.freeze({
    id: `workspace:${key}`,
    destinationKey: key,
    contributionId: `cadence-workspace-${product}`,
    path,
    product,
    routeName: key,
    requiredRoles: roles,
    requiresI18n,
    admitted: true,
    admittedOrder: order,
    revision: 1,
  });
}

const CANONICAL_SEEDS: readonly DeclSeed[] = [
  // Blueprint
  [10, "study", "/blueprint/studies", "blueprint"],
  [11, "blueprint-mdr", "/blueprint/mdr", "blueprint", DESIGNER_ADMIN_ROLES],
  [
    12,
    "blueprint-digitization",
    "/blueprint/digitization",
    "blueprint",
    DESIGNER_ADMIN_ROLES,
  ],
  [
    13,
    "blueprint-amendments",
    "/blueprint/amendments",
    "blueprint",
    CLINICAL_OPERATIONS_ROLES,
  ],
  // Folio
  [20, "folio-ecrf", "/folio/ecrf", "folio", ECRF_ROUTE_ROLES, true],
  [21, "folio-rules", "/folio/rules", "folio", DESIGNER_ADMIN_ROLES],
  [22, "folio-coding", "/folio/coding", "folio", DATA_GOVERNANCE_ROLES],
  [
    23,
    "folio-observation",
    "/folio/observations/:observationRef",
    "folio",
    OBSERVATION_ROUTE_ROLES,
  ],
  [
    24,
    "folio-data-lock",
    "/folio/data-lock",
    "folio",
    STUDY_CLOSEOUT_READ_ROLES,
  ],
  // Atlas
  [30, "atlas-ctms", "/atlas/ctms", "atlas", CTMS_ROUTE_ROLES],
  [31, "atlas-ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES],
  [32, "atlas-etmf", "/atlas/etmf", "atlas", ETMF_ROUTE_ROLES],
  [33, "atlas-tickets", "/atlas/tickets", "atlas"],
  [34, "atlas-training", "/atlas/training", "atlas"],
  // Beacon
  [40, "beacon-icf-builder", "/beacon-admin/icf-builder", "beacon", [], true],
  [
    41,
    "beacon-econsent-authoring",
    "/beacon-admin/econsent-authoring",
    "beacon",
    DESIGNER_ADMIN_ROLES,
    true,
  ],
  [42, "beacon-dct", "/beacon-admin/dct", "beacon", CLINICAL_OPERATIONS_ROLES],
  [43, "beacon-lay-summaries", "/beacon-admin/lay-summaries", "beacon"],
  // Assure
  [50, "assure-quality", "/assure/quality", "assure", QUALITY_ROLES],
  [51, "assure-audit", "/assure/audit", "assure", AUDIT_ROLES],
  [52, "assure-auditor", "/assure/auditor", "assure", AUDIT_ROLES],
  [53, "assure-knowledge", "/assure/knowledge", "assure"],
  [54, "assure-exports", "/assure/exports", "assure", EXPORT_ROUTE_ROLES],
  // Cadence Core
  [60, "notifications", "/notifications", "core"],
  [61, "overview", "/overview", "core"],
];

const LEGACY_ALIAS_SEEDS: readonly DeclSeed[] = [
  [101, "mdr", "/blueprint/mdr", "blueprint", DESIGNER_ADMIN_ROLES],
  [
    102,
    "digitization",
    "/blueprint/digitization",
    "blueprint",
    DESIGNER_ADMIN_ROLES,
  ],
  [
    103,
    "amendment-diff",
    "/blueprint/amendments",
    "blueprint",
    CLINICAL_OPERATIONS_ROLES,
  ],
  [104, "ecrf", "/folio/ecrf", "folio", ECRF_ROUTE_ROLES, true],
  [
    105,
    "observation",
    "/folio/observations/:observationRef",
    "folio",
    OBSERVATION_ROUTE_ROLES,
  ],
  [106, "rules", "/folio/rules", "folio", DESIGNER_ADMIN_ROLES],
  [107, "coding", "/folio/coding", "folio", DATA_GOVERNANCE_ROLES],
  [108, "data-lock", "/folio/data-lock", "folio", STUDY_CLOSEOUT_READ_ROLES],
  [109, "ctms", "/atlas/ctms", "atlas", CTMS_ROUTE_ROLES],
  [110, "ssu", "/atlas/ssu", "atlas", SSU_ROUTE_ROLES],
  [111, "etmf", "/atlas/etmf", "atlas", ETMF_ROUTE_ROLES],
  [112, "tickets", "/atlas/tickets", "atlas"],
  [113, "training", "/atlas/training", "atlas"],
  [114, "icf-builder", "/beacon-admin/icf-builder", "beacon", [], true],
  [
    115,
    "econsent-authoring",
    "/beacon-admin/econsent-authoring",
    "beacon",
    DESIGNER_ADMIN_ROLES,
    true,
  ],
  [116, "dct", "/beacon-admin/dct", "beacon", CLINICAL_OPERATIONS_ROLES],
  [117, "lay-summaries", "/beacon-admin/lay-summaries", "beacon"],
  [118, "quality", "/assure/quality", "assure", QUALITY_ROLES],
  [119, "knowledge", "/assure/knowledge", "assure"],
  [120, "audit", "/assure/audit", "assure", AUDIT_ROLES],
  [121, "auditor", "/assure/auditor", "assure", AUDIT_ROLES],
  [122, "exports", "/assure/exports", "assure", EXPORT_ROUTE_ROLES],
];

/**
 * Canonical admitted declarations for all 2+8 Cadence Workspace staff destinations.
 */
export const WORKSPACE_ADMITTED_DESTINATIONS: readonly AdmittedDestinationDeclaration[] =
  Object.freeze([...CANONICAL_SEEDS, ...LEGACY_ALIAS_SEEDS].map(buildDecl));

const VALID_ROOT_PRODUCTS = new Set<string>([
  "blueprint",
  "folio",
  "atlas",
  "beacon",
  "assure",
  "core",
]);

const PRODUCT_PATH_PREFIXES: readonly (readonly [
  string,
  CadenceStaffProduct,
])[] = [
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

function resolveStudyStageProduct(stageValue: unknown): CadenceStaffProduct {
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
  if (
    typeof metaProduct !== "string" ||
    !VALID_ROOT_PRODUCTS.has(metaProduct)
  ) {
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
