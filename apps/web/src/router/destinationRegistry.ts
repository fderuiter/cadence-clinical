import {
  STAFF_PRODUCT_DEFINITIONS,
  type AdmittedDestinationDeclaration,
  type CadenceStaffProduct,
  type DestinationContextIdentity,
  type DestinationLoadResult,
  type DestinationResolutionResult,
  type ProductSwitcherItem,
} from "./workspaceRoles";
import {
  SEALED_ADMISSION_MANIFEST,
  WORKSPACE_ADMITTED_DESTINATIONS,
} from "./workspaceDestinations";
import { registerScopeRevocationHandler } from "../api/revocationBridge";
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
  type GrantVerifier,
  type OpenDestinationOptions,
} from "./workspaceRegistryHelpers";

export * from "./workspaceRoles";
export {
  SEALED_ADMISSION_MANIFEST,
  WORKSPACE_ADMITTED_DESTINATIONS,
  resolveProductFromRoute,
} from "./workspaceDestinations";
export {
  buildContextIdentityKey,
  computeCanonicalAdmissionDigest,
  type GrantVerifier,
  type OpenDestinationOptions,
} from "./workspaceRegistryHelpers";

export interface DestinationRegistryOptions {
  readonly sealedManifest?: ReadonlyMap<string, string> | null;
  readonly enforceSealedAdmission?: boolean;
}

export type RevocationListener = (event: {
  readonly department: string;
  readonly siteId: string;
  readonly effectiveAtMs: number;
  readonly reason?: string;
}) => void;

export function createDestinationRegistry(
  initialDeclarations: readonly AdmittedDestinationDeclaration[] = [],
  options?: DestinationRegistryOptions
) {
  const sealedManifest = options?.sealedManifest ?? null;
  const enforceSealed = Boolean(
    options?.enforceSealedAdmission && sealedManifest
  );
  const declarations = [...initialDeclarations];
  const revocations = new Map<string, number>();
  const revocationListeners = new Set<RevocationListener>();
  let activeContext: DestinationContextIdentity | null = null;
  let activeContextKey = "";
  let navigationSeq = 0;

  const register = (decl: AdmittedDestinationDeclaration): void => {
    if (enforceSealed && !isDeclarationValid(decl, sealedManifest)) {
      throw new Error(
        `Destination contribution "${decl.id}" rejected by sealed production admission policy.`
      );
    }
    declarations.push(decl);
  };
  const listDeclarations = (): readonly AdmittedDestinationDeclaration[] =>
    declarations;
  const hasDestinationKey = (key: string): boolean =>
    Boolean(
      key.trim() && declarations.some((d) => d.destinationKey === key.trim())
    );
  const setActiveContext = (context: DestinationContextIdentity): string => {
    activeContext = context;
    activeContextKey = buildContextIdentityKey(context);
    navigationSeq += 1;
    return activeContextKey;
  };
  const getActiveContext = () => activeContext;
  const clearRevocations = () => revocations.clear();
  const clearScopeRevocation = (
    context: Pick<DestinationContextIdentity, "department" | "siteId">
  ) => revocations.delete(scopeRevocationKey(context));
  const subscribeRevocations = (listener: RevocationListener) => {
    revocationListeners.add(listener);
    return () => revocationListeners.delete(listener);
  };
  const revokeGrant = (
    context: Pick<DestinationContextIdentity, "department" | "siteId">,
    effectiveAtMs = Date.now(),
    reason?: string
  ) => {
    revocations.set(scopeRevocationKey(context), effectiveAtMs);
    const event = Object.freeze({ ...context, effectiveAtMs, reason });
    for (const listener of revocationListeners) {
      try {
        listener(event);
      } catch {
        /* isolate subscriber errors */
      }
    }
  };
  const isScopeRevoked = (
    context: Pick<DestinationContextIdentity, "department" | "siteId">,
    now = Date.now()
  ) => (revocations.get(scopeRevocationKey(context)) ?? Infinity) <= now;
  function resolveAuthorizedKey(key: string, roles: readonly string[]) {
    const candidates = declarations.filter(
      (d) => isDeclarationValid(d, sealedManifest) && d.destinationKey === key
    );
    if (!candidates.length) return null;
    const winner = selectWinningDeclaration(candidates);
    return isAuthorizedForDeclaration(winner, roles) ? winner : null;
  }
  function resolveProductLanding(
    product: CadenceStaffProduct,
    roles: readonly string[]
  ): AdmittedDestinationDeclaration | null {
    const byKey = (k: string) => resolveAuthorizedKey(k, roles);
    if (product === "blueprint") return byKey("study");
    if (product === "folio")
      return firstAuthorizedKey(["folio-ecrf", "folio-rules"], byKey);
    if (product === "atlas")
      return firstAuthorizedKey(getAtlasPriorityKeys(roles), byKey);
    if (product === "beacon") return byKey("beacon-icf-builder");
    return product === "assure"
      ? firstAuthorizedKey(
          ["assure-quality", "assure-audit", "assure-knowledge"],
          byKey
        )
      : null;
  }

  function findAuthorizedRecoveryPath(roles: readonly string[]): string {
    for (const product of STAFF_PRODUCT_DEFINITIONS) {
      const landing = resolveProductLanding(product.id, roles);
      if (landing) return landing.path;
    }
    return roles.length > 0 ? "/overview" : "/forbidden";
  }

  function resolve(
    destinationKey: string,
    context: DestinationContextIdentity,
    contributionId?: string
  ): DestinationResolutionResult {
    const cleanKey = destinationKey.trim();
    const scoped = cleanKey
      ? declarations.filter(
          (d) =>
            isDeclarationValid(d, sealedManifest) &&
            d.destinationKey === cleanKey &&
            (!contributionId || d.contributionId === contributionId) &&
            matchesContextScope(d, context)
        )
      : [];
    if (!scoped.length) {
      return {
        status: "unavailable",
        reason: "unknown-destination",
        recoveryPath: findAuthorizedRecoveryPath(context.roles),
      };
    }
    const winner = selectWinningDeclaration(scoped);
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
    verifyGrant?: GrantVerifier
  ): Promise<boolean> {
    if (
      isScopeRevoked(context, now) ||
      (typeof context.revokedAtMs === "number" && now >= context.revokedAtMs) ||
      (activeContext &&
        !isAuthorizedForDeclaration(declaration, activeContext.roles))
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
    options?: OpenDestinationOptions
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
    subscribeRevocations,
    clearRevocations,
    clearScopeRevocation,
    isScopeRevoked,
    resolve,
    resolveProductLanding,
    openDestination,
    findAuthorizedRecoveryPath,
  };
}

export type DestinationRegistry = ReturnType<typeof createDestinationRegistry>;
export const workspaceDestinationRegistry: DestinationRegistry =
  createDestinationRegistry(WORKSPACE_ADMITTED_DESTINATIONS, {
    sealedManifest: SEALED_ADMISSION_MANIFEST,
    enforceSealedAdmission: true,
  });

registerProductLandingResolver(
  workspaceDestinationRegistry.resolveProductLanding
);
registerScopeRevocationHandler(({ department, siteId, reason }) => {
  const active = workspaceDestinationRegistry.getActiveContext();
  if (!active) return false;
  workspaceDestinationRegistry.revokeGrant(
    {
      department: department || active.department || "*",
      siteId: siteId || active.siteId || "*",
    },
    Date.now(),
    reason
  );
  return true;
});

export function buildProductSwitcherItems(
  options: Parameters<typeof buildProductSwitcherItemsFromRegistry>[1] & {
    registry?: DestinationRegistry;
  }
): ProductSwitcherItem[] {
  return buildProductSwitcherItemsFromRegistry(
    options.registry ?? workspaceDestinationRegistry,
    options
  );
}
