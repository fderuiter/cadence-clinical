import type { DeclSeed } from "./routeTypes";
import { computeCanonicalAdmissionDigest } from "./workspaceRegistryHelpers";
import {
  type AdmittedDestinationDeclaration,
  type CadenceRootProduct,
  type CadenceStaffProduct,
} from "./workspaceRoles";

function buildDecl([
  order,
  key,
  path,
  product,
  roles = [],
  requiresI18n = false,
  allowAuthenticatedBase = false,
]: DeclSeed): AdmittedDestinationDeclaration {
  const baseDecl: AdmittedDestinationDeclaration = {
    id: `workspace:${key}`,
    destinationKey: key,
    contributionId: `cadence-workspace-${product}`,
    path,
    product,
    routeName: key,
    requiredRoles: roles,
    requiresI18n,
    allowAuthenticatedBase,
    origin: "self",
    admitted: true,
    admittedOrder: order,
    revision: 1,
  };
  return Object.freeze({
    ...baseDecl,
    integrity: computeCanonicalAdmissionDigest(baseDecl),
  });
}

const seedModules = import.meta.glob<readonly DeclSeed[]>("./routes/*.ts", {
  eager: true,
  import: "destinationSeeds",
});

const DISCOVERED_SEEDS: readonly DeclSeed[] = Object.keys(seedModules)
  .sort()
  .flatMap((key) => seedModules[key] ?? [])
  .sort((a, b) => a[0] - b[0]);

/**
 * Canonical admitted declarations for all 2+8 Cadence Workspace staff destinations.
 */
export const WORKSPACE_ADMITTED_DESTINATIONS: readonly AdmittedDestinationDeclaration[] =
  Object.freeze(DISCOVERED_SEEDS.map(buildDecl));

/**
 * Sealed build-time admission manifest mapping each canonical declaration ID
 * to its verified origin-bound integrity digest (`WORK-NFR-715`, `WORK-ADR-703`).
 */
export const SEALED_ADMISSION_MANIFEST: ReadonlyMap<string, string> =
  Object.freeze(
    new Map(
      WORKSPACE_ADMITTED_DESTINATIONS.map((decl) => [
        decl.id,
        decl.integrity ?? "",
      ])
    )
  );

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
