import {
  STAFF_PRODUCT_DEFINITIONS,
  type AdmittedDestinationDeclaration,
  type CadenceRootProduct,
  type CadenceStaffProduct,
  type DestinationContextIdentity,
  type DestinationLoadResult,
  type DestinationResolutionResult,
  type ProductSwitcherItem,
} from "./workspaceRoles";
import { WORKSPACE_ADMITTED_DESTINATIONS } from "./workspaceDestinations";
import { buildProductSwitcherItemsFromRegistry } from "./productSwitcher";
import { registerProductLandingResolver } from "./redirectHelpers";
import {
  buildContextIdentityKey,
  firstAuthorizedKey,
  getAtlasPriorityKeys,
  isAuthorizedForDeclaration,
  isDeclarationValid,
  matchesContextScope,
  scopeRevocationKey,
  selectWinningDeclaration,
} from "./workspaceRegistryHelpers";

export * from "./workspaceRoles";
export {
  WORKSPACE_ADMITTED_DESTINATIONS,
  resolveProductFromRoute,
} from "./workspaceDestinations";
export { buildContextIdentityKey } from "./workspaceRegistryHelpers";

export function createDestinationRegistry(
  initialDeclarations: readonly AdmittedDestinationDeclaration[] = []
) {
  const declarations = [...initialDeclarations];
  const revocations = new Map<string, number>();
  let activeContext: DestinationContextIdentity | null = null;
  let activeContextKey = "";
  let navigationSeq = 0;

  const register = (decl: AdmittedDestinationDeclaration): void => {
    declarations.push(decl);
  };
  const listDeclarations = (): readonly AdmittedDestinationDeclaration[] =>
    declarations;
  const hasDestinationKey = (key: string): boolean => {
    const clean = key.trim();
    return Boolean(
      clean && declarations.some((d) => d.destinationKey === clean)
    );
  };
  const setActiveContext = (context: DestinationContextIdentity): string => {
    activeContext = context;
    activeContextKey = buildContextIdentityKey(context);
    navigationSeq += 1;
    return activeContextKey;
  };
  const getActiveContext = (): DestinationContextIdentity | null =>
    activeContext;
  const clearRevocations = (): void => {
    revocations.clear();
  };
  const revokeGrant = (
    context: Pick<DestinationContextIdentity, "department" | "siteId">,
    effectiveAtMs: number = Date.now()
  ): void => {
    revocations.set(scopeRevocationKey(context), effectiveAtMs);
  };
  const isScopeRevoked = (
    context: Pick<DestinationContextIdentity, "department" | "siteId">,
    now: number = Date.now()
  ): boolean => {
    const at = revocations.get(scopeRevocationKey(context));
    return at !== undefined && now >= at;
  };

  function resolveAuthorizedKey(
    destinationKey: string,
    roles: readonly string[]
  ): AdmittedDestinationDeclaration | null {
    const candidates = declarations.filter(
      (d) => isDeclarationValid(d) && d.destinationKey === destinationKey
    );
    if (candidates.length === 0) return null;
    const winner = selectWinningDeclaration(candidates);
    return isAuthorizedForDeclaration(winner, roles) ? winner : null;
  }

  function resolveProductLanding(
    product: CadenceStaffProduct,
    roles: readonly string[]
  ): AdmittedDestinationDeclaration | null {
    const byKey = (key: string) => resolveAuthorizedKey(key, roles);
    if (product === "blueprint") return byKey("study");
    if (product === "folio") {
      return firstAuthorizedKey(["folio-ecrf", "folio-rules"], byKey);
    }
    if (product === "atlas") {
      return firstAuthorizedKey(getAtlasPriorityKeys(roles), byKey);
    }
    if (product === "beacon") return byKey("beacon-icf-builder");
    if (product === "assure") {
      return firstAuthorizedKey(
        ["assure-quality", "assure-audit", "assure-knowledge"],
        byKey
      );
    }
    return null;
  }

  function findAuthorizedRecoveryPath(roles: readonly string[]): string {
    for (const product of STAFF_PRODUCT_DEFINITIONS) {
      const landing = resolveProductLanding(product.id, roles);
      if (landing) return landing.path;
    }
    return "/overview";
  }

  function resolve(
    destinationKey: string,
    context: DestinationContextIdentity,
    contributionId?: string
  ): DestinationResolutionResult {
    const cleanKey = destinationKey.trim();
    const scopedCandidates = cleanKey
      ? declarations.filter(
          (d) =>
            isDeclarationValid(d) &&
            d.destinationKey === cleanKey &&
            (!contributionId || d.contributionId === contributionId) &&
            matchesContextScope(d, context)
        )
      : [];
    if (scopedCandidates.length === 0) {
      return {
        status: "unavailable",
        reason: "unknown-destination",
        recoveryPath: findAuthorizedRecoveryPath(context.roles),
      };
    }
    const winner = selectWinningDeclaration(scopedCandidates);
    if (!isAuthorizedForDeclaration(winner, context.roles)) {
      return { status: "denied", reason: "unauthorized" };
    }
    return {
      status: "resolved",
      declaration: winner,
      contextKey: buildContextIdentityKey(context),
    };
  }

  async function isGrantStillValid(
    declaration: AdmittedDestinationDeclaration,
    context: DestinationContextIdentity,
    now: number,
    verifyGrant?: (
      d: AdmittedDestinationDeclaration,
      c: DestinationContextIdentity
    ) => boolean | Promise<boolean>
  ): Promise<boolean> {
    if (isScopeRevoked(context, now)) return false;
    if (typeof context.revokedAtMs === "number" && now >= context.revokedAtMs) {
      return false;
    }
    if (
      activeContext &&
      !isAuthorizedForDeclaration(declaration, activeContext.roles)
    ) {
      return false;
    }
    return verifyGrant
      ? Boolean(await verifyGrant(declaration, context))
      : true;
  }

  async function openDestination<T>(
    destinationKey: string,
    context: DestinationContextIdentity,
    loader: (
      d: AdmittedDestinationDeclaration,
      originKey: string
    ) => Promise<T>,
    options?: {
      contributionId?: string;
      nowMs?: () => number;
      verifyGrant?: (
        d: AdmittedDestinationDeclaration,
        c: DestinationContextIdentity
      ) => boolean | Promise<boolean>;
    }
  ): Promise<DestinationLoadResult<T>> {
    const resolution = resolve(
      destinationKey,
      context,
      options?.contributionId
    );
    if (resolution.status !== "resolved") return resolution;
    const originContextKey = setActiveContext(context);
    const originSeq = navigationSeq;
    const payload = await loader(resolution.declaration, originContextKey);
    if (activeContextKey !== originContextKey || navigationSeq !== originSeq) {
      return { status: "discarded", reason: "context-changed" };
    }
    const now = options?.nowMs ? options.nowMs() : Date.now();
    const stillValid = await isGrantStillValid(
      resolution.declaration,
      context,
      now,
      options?.verifyGrant
    );
    if (!stillValid) {
      return {
        status: "revoked",
        reason: "grant-revoked",
        recoveryPath: findAuthorizedRecoveryPath(activeContext?.roles ?? []),
      };
    }
    return {
      status: "attached",
      declaration: resolution.declaration,
      contextKey: originContextKey,
      payload,
    };
  }

  return {
    register,
    listDeclarations,
    hasDestinationKey,
    setActiveContext,
    getActiveContext,
    revokeGrant,
    clearRevocations,
    isScopeRevoked,
    resolve,
    resolveProductLanding,
    openDestination,
    findAuthorizedRecoveryPath,
  };
}

export type DestinationRegistry = ReturnType<typeof createDestinationRegistry>;
export const workspaceDestinationRegistry: DestinationRegistry =
  createDestinationRegistry(WORKSPACE_ADMITTED_DESTINATIONS);

registerProductLandingResolver(
  workspaceDestinationRegistry.resolveProductLanding
);

export function buildProductSwitcherItems(options: {
  roles: readonly string[];
  scope: {
    studyCode?: string;
    siteId?: string;
    subjectCode?: string;
    participantRef?: string;
  };
  activeProduct: CadenceRootProduct;
  registry?: DestinationRegistry;
}): ProductSwitcherItem[] {
  return buildProductSwitcherItemsFromRegistry(
    options.registry ?? workspaceDestinationRegistry,
    options
  );
}
