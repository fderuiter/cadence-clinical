import { hasRequiredRole } from "../canvas/paletteScope";

export const ASSURE_CAPABILITY_KEYS = Object.freeze([
  "assure.ctq.write",
  "assure.capa.write",
  "assure.lock.readiness",
  "assure.lock.enforce",
  "assure.inspection.export",
  "assure.kri.read",
  "assure.kri.write",
  "assure.kri.evaluate",
  "assure.kri.review",
  "assure.disposition.read",
  "assure.disposition.write",
] as const);

export interface AssureCapabilities {
  readonly canWriteCtq: boolean;
  readonly canWriteCapa: boolean;
  readonly canEvaluateLockReadiness: boolean;
  readonly canEnforceLock: boolean;
  readonly canExportInspectionBinder: boolean;
  readonly canReadKri: boolean;
  readonly canWriteKri: boolean;
  readonly canEvaluateKri: boolean;
  readonly canReviewKri: boolean;
  readonly canReadDisposition: boolean;
  readonly canWriteDisposition: boolean;
}

export const EMPTY_ASSURE_CAPABILITIES: AssureCapabilities = Object.freeze({
  canWriteCtq: false,
  canWriteCapa: false,
  canEvaluateLockReadiness: false,
  canEnforceLock: false,
  canExportInspectionBinder: false,
  canReadKri: false,
  canWriteKri: false,
  canEvaluateKri: false,
  canReviewKri: false,
  canReadDisposition: false,
  canWriteDisposition: false,
});

const DEMO_ASSURE_WRITE_ROLES: readonly string[] = Object.freeze([
  "sponsor_admin",
  "super_admin",
  "data_manager",
  "sponsor_designer",
]);

export function mapCapabilityRecordToAssureCapabilities(
  record: Record<string, boolean> | null | undefined
): AssureCapabilities {
  if (!record) return EMPTY_ASSURE_CAPABILITIES;
  return Object.freeze({
    canWriteCtq: record["assure.ctq.write"] === true,
    canWriteCapa: record["assure.capa.write"] === true,
    canEvaluateLockReadiness: record["assure.lock.readiness"] === true,
    canEnforceLock: record["assure.lock.enforce"] === true,
    canExportInspectionBinder: record["assure.inspection.export"] === true,
    canReadKri: record["assure.kri.read"] === true,
    canWriteKri: record["assure.kri.write"] === true,
    canEvaluateKri: record["assure.kri.evaluate"] === true,
    canReviewKri: record["assure.kri.review"] === true,
    canReadDisposition: record["assure.disposition.read"] === true,
    canWriteDisposition: record["assure.disposition.write"] === true,
  });
}

export function resolveDemoAssureCapabilities(
  roles: readonly string[]
): AssureCapabilities {
  const canMutate = hasRequiredRole(roles, DEMO_ASSURE_WRITE_ROLES);
  const canSign = hasRequiredRole(roles, ["sponsor_admin", "super_admin"]);
  return Object.freeze({
    canWriteCtq: canMutate,
    canWriteCapa: canMutate,
    canEvaluateLockReadiness: canMutate,
    canEnforceLock: canSign,
    canExportInspectionBinder: canMutate,
    canReadKri: true,
    canWriteKri: canMutate,
    canEvaluateKri: canMutate,
    canReviewKri: canMutate,
    canReadDisposition: true,
    canWriteDisposition: canSign,
  });
}
