import { hasRequiredRole } from "../canvas/paletteScope";
import { isScreenAvailable } from "./availability";
import {
  buildProductSwitcherItems,
  resolveProductFromRoute,
  STAFF_PRODUCT_DEFINITIONS,
  type CadenceRootProduct,
  type CadenceStaffProduct,
  type ProductSwitcherItem,
  type StaffProductDefinition,
} from "./productShell";

export {
  buildProductSwitcherItems,
  resolveProductFromRoute,
  STAFF_PRODUCT_DEFINITIONS,
  type CadenceRootProduct,
  type CadenceStaffProduct,
  type ProductSwitcherItem,
  type StaffProductDefinition,
};

export interface AdmittedDestinationDeclaration {
  readonly id: string;
  readonly destinationKey: string;
  readonly contributionId: string;
  readonly path: string;
  readonly product: CadenceRootProduct;
  readonly routeName: string;
  readonly requiredRoles: readonly string[];
  readonly department?: string;
  readonly siteId?: string;
  readonly admitted: boolean;
  readonly admittedOrder: number;
  readonly revision: number;
}

export interface DestinationContextIdentity {
  readonly tenantId?: string;
  readonly department: string;
  readonly siteId: string;
  readonly studyCode?: string;
  readonly subjectCode?: string;
  readonly roles: readonly string[];
  readonly revokedAtMs?: number;
}

export type DestinationResolutionResult =
  | { readonly status: "resolved"; readonly declaration: AdmittedDestinationDeclaration; readonly contextKey: string }
  | { readonly status: "unavailable"; readonly reason: "unknown-destination"; readonly recoveryPath: string }
  | { readonly status: "denied"; readonly reason: "unauthorized" };

export type DestinationLoadResult<T = unknown> =
  | { readonly status: "attached"; readonly declaration: AdmittedDestinationDeclaration; readonly contextKey: string; readonly payload: T }
  | { readonly status: "discarded"; readonly reason: "context-changed" }
  | { readonly status: "revoked"; readonly reason: "grant-revoked"; readonly recoveryPath: string }
  | { readonly status: "unavailable"; readonly reason: "unknown-destination"; readonly recoveryPath: string }
  | { readonly status: "denied"; readonly reason: "unauthorized" };

function normalizeToken(value: string | undefined | null): string {
  return typeof value === "string" ? value.trim().toLowerCase() : "";
}

export function buildContextIdentityKey(
  context: DestinationContextIdentity
): string {
  return [
    normalizeToken(context.tenantId) || "default",
    normalizeToken(context.department) || "*",
    normalizeToken(context.siteId) || "*",
    normalizeToken(context.studyCode) || "*",
    normalizeToken(context.subjectCode) || "*",
  ].join("::");
}

function scopeRevocationKey(
  context: Pick<DestinationContextIdentity, "department" | "siteId">
): string {
  return `${normalizeToken(context.department)}::${normalizeToken(context.siteId)}`;
}

function isDeclarationValid(decl: AdmittedDestinationDeclaration): boolean {
  return (
    decl.admitted === true &&
    typeof decl.destinationKey === "string" &&
    decl.destinationKey.trim().length > 0 &&
    typeof decl.path === "string" &&
    decl.path.startsWith("/") &&
    typeof decl.routeName === "string" &&
    decl.routeName.trim().length > 0 &&
    isScreenAvailable(decl.routeName)
  );
}

function matchesContextScope(
  decl: AdmittedDestinationDeclaration,
  context: DestinationContextIdentity
): boolean {
  const declDept = normalizeToken(decl.department);
  const declSite = normalizeToken(decl.siteId);
  if (declDept && declDept !== normalizeToken(context.department)) return false;
  if (declSite && declSite !== normalizeToken(context.siteId)) return false;
  return true;
}

function isAuthorizedForDeclaration(
  decl: AdmittedDestinationDeclaration,
  roles: readonly string[]
): boolean {
  if (!decl.requiredRoles || decl.requiredRoles.length === 0) return true;
  return hasRequiredRole(roles, decl.requiredRoles);
}

function selectWinningDeclaration(
  candidates: readonly AdmittedDestinationDeclaration[]
): AdmittedDestinationDeclaration {
  let winner = candidates[0];
  for (let i = 1; i < candidates.length; i += 1) {
    const candidate = candidates[i];
    const higherOrder = candidate.admittedOrder > winner.admittedOrder;
    const sameOrderHigherRev =
      candidate.admittedOrder === winner.admittedOrder &&
      candidate.revision >= winner.revision;
    if (higherOrder || sameOrderHigherRev) winner = candidate;
  }
  return winner;
}

/**
 * WORK-FEAT-701 Admitted Destination Registry.
 * Enforces last-valid admitted-declaration precedence, bounded unknown-destination
 * handling, originating-context identity binding, fail-closed denial, and
 * post-navigation grant revocation withholding with authorized recovery.
 */
export function createDestinationRegistry(
  initialDeclarations: readonly AdmittedDestinationDeclaration[] = []
) {
  const declarations: AdmittedDestinationDeclaration[] = [
    ...initialDeclarations,
  ];
  const revocations = new Map<string, number>();
  let activeContext: DestinationContextIdentity | null = null;
  let activeContextKey = "";
  let navigationSeq = 0;

  function register(declaration: AdmittedDestinationDeclaration): void {
    declarations.push(declaration);
  }

  function setActiveContext(context: DestinationContextIdentity): string {
    activeContext = context;
    activeContextKey = buildContextIdentityKey(context);
    navigationSeq += 1;
    return activeContextKey;
  }

  function getActiveContext(): DestinationContextIdentity | null {
    return activeContext;
  }

  function findAuthorizedRecoveryPath(roles: readonly string[]): string {
    for (const product of STAFF_PRODUCT_DEFINITIONS) {
      if (
        product.requiredRoles.length === 0 ||
        hasRequiredRole(roles, product.requiredRoles)
      ) {
        return product.defaultPath;
      }
    }
    return "/overview";
  }

  function revokeGrant(
    context: Pick<DestinationContextIdentity, "department" | "siteId">,
    effectiveAtMs: number = Date.now()
  ): void {
    revocations.set(scopeRevocationKey(context), effectiveAtMs);
  }

  function resolve(
    destinationKey: string,
    context: DestinationContextIdentity,
    contributionId?: string
  ): DestinationResolutionResult {
    const cleanKey = destinationKey.trim();
    const scopedCandidates = cleanKey
      ? declarations.filter(
          (decl) =>
            isDeclarationValid(decl) &&
            decl.destinationKey === cleanKey &&
            (!contributionId || decl.contributionId === contributionId) &&
            matchesContextScope(decl, context)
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
      decl: AdmittedDestinationDeclaration,
      originContext: DestinationContextIdentity
    ) => boolean | Promise<boolean>
  ): Promise<boolean> {
    const scopeRevokedAt = revocations.get(scopeRevocationKey(context));
    if (scopeRevokedAt !== undefined && now >= scopeRevokedAt) return false;
    if (typeof context.revokedAtMs === "number" && now >= context.revokedAtMs) {
      return false;
    }
    if (
      activeContext &&
      !isAuthorizedForDeclaration(declaration, activeContext.roles)
    ) {
      return false;
    }
    if (verifyGrant) {
      return Boolean(await verifyGrant(declaration, context));
    }
    return true;
  }

  async function openDestination<T>(
    destinationKey: string,
    context: DestinationContextIdentity,
    loader: (
      declaration: AdmittedDestinationDeclaration,
      originContextKey: string
    ) => Promise<T>,
    options?: {
      contributionId?: string;
      nowMs?: () => number;
      verifyGrant?: (
        declaration: AdmittedDestinationDeclaration,
        originContext: DestinationContextIdentity
      ) => boolean | Promise<boolean>;
    }
  ): Promise<DestinationLoadResult<T>> {
    const resolution = resolve(destinationKey, context, options?.contributionId);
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
    setActiveContext,
    getActiveContext,
    revokeGrant,
    resolve,
    openDestination,
    findAuthorizedRecoveryPath,
  };
}
