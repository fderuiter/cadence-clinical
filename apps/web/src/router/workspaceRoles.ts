export type CadenceStaffProduct =
  "blueprint" | "folio" | "atlas" | "beacon" | "assure";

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

export interface ProductSwitcherItem {
  readonly id: string;
  readonly product: CadenceStaffProduct;
  readonly label: string;
  readonly to: string;
  readonly active: boolean;
}

export interface AdmittedDestinationDeclaration {
  readonly id: string;
  readonly destinationKey: string;
  readonly contributionId: string;
  readonly path: string;
  readonly product: CadenceRootProduct;
  readonly routeName: string;
  readonly requiredRoles: readonly string[];
  readonly requiresI18n?: boolean;
  readonly allowAuthenticatedBase?: boolean;
  readonly origin?: string;
  readonly integrity?: string;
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
  | {
      readonly status: "resolved";
      readonly declaration: AdmittedDestinationDeclaration;
      readonly contextKey: string;
    }
  | {
      readonly status: "unavailable";
      readonly reason: "unknown-destination";
      readonly recoveryPath: string;
    }
  | { readonly status: "denied"; readonly reason: "unauthorized" };

export type DestinationLoadResult<T = unknown> =
  | {
      readonly status: "attached";
      readonly declaration: AdmittedDestinationDeclaration;
      readonly contextKey: string;
      readonly payload: T;
    }
  | { readonly status: "discarded"; readonly reason: "context-changed" }
  | {
      readonly status: "revoked";
      readonly reason: "grant-revoked";
      readonly recoveryPath: string;
    }
  | {
      readonly status: "unavailable";
      readonly reason: "unknown-destination";
      readonly recoveryPath: string;
    }
  | { readonly status: "denied"; readonly reason: "unauthorized" };

/**
 * Canonical RBAC role sets shared across router, product switcher,
 * destination registry, and command palette to prevent role drift.
 */
export const DESIGNER_ADMIN_ROLES: readonly string[] = Object.freeze([
  "sponsor_designer",
  "data_manager",
  "sponsor_admin",
]);
export const AUDIT_ROLES: readonly string[] = Object.freeze([
  "auditor",
  "tmf_auditor",
  "sponsor_admin",
]);
export const ECRF_ROUTE_ROLES: readonly string[] = Object.freeze([
  "site_investigator",
  "crc",
  "trial_coordinator",
  "data_manager",
  "sponsor_admin",
  "cra",
  "monitor",
]);
export const OBSERVATION_ROUTE_ROLES: readonly string[] = Object.freeze([
  ...ECRF_ROUTE_ROLES,
  "sponsor_mm",
  "medical_monitor",
  "safety_reviewer",
  "safety_officer",
  "auditor",
  "tmf_auditor",
]);
export const CTMS_ROUTE_ROLES: readonly string[] = Object.freeze([
  "cra",
  "monitor",
  "data_manager",
  "sponsor_admin",
  "unblinded_statistician",
  "pharmacist",
  "trial_coordinator",
]);
export const SSU_ROUTE_ROLES: readonly string[] = Object.freeze([
  ...CTMS_ROUTE_ROLES,
  "site_investigator",
  "crc",
]);
export const EXPORT_ROUTE_ROLES: readonly string[] = Object.freeze([
  "data_manager",
  "sponsor_designer",
  "sponsor_admin",
  "super_admin",
  "auditor",
  "tmf_auditor",
]);
export const QUALITY_ROLES: readonly string[] = Object.freeze([
  ...EXPORT_ROUTE_ROLES,
  "cra",
  "monitor",
  "site_investigator",
  "crc",
]);
export const ETMF_ROUTE_ROLES: readonly string[] = Object.freeze([
  "cra",
  "monitor",
  "data_manager",
  "site_investigator",
  "crc",
  "auditor",
  "tmf_auditor",
  "sponsor_admin",
]);
export const CEC_ADJUDICATION_ROLES: readonly string[] = Object.freeze([
  "site_investigator",
  "crc",
  "data_manager",
  "sponsor_admin",
  "cra",
  "monitor",
  "sponsor_designer",
  "auditor",
  "tmf_auditor",
]);
export const CLINICAL_OPERATIONS_ROLES: readonly string[] = Object.freeze([
  "sponsor_designer",
  "data_manager",
  "sponsor_admin",
  "super_admin",
  "cra",
  "monitor",
  "site_investigator",
  "crc",
]);
export const DEVICE_INVESTIGATION_ROLES: readonly string[] = Object.freeze([
  "site_investigator",
  "crc",
  "data_manager",
  "sponsor_admin",
  "cra",
  "monitor",
  "sponsor_designer",
  "auditor",
]);
export const DATA_GOVERNANCE_ROLES: readonly string[] = Object.freeze([
  "data_manager",
  "sponsor_designer",
  "sponsor_admin",
  "super_admin",
]);
export const STUDY_CLOSEOUT_READ_ROLES: readonly string[] = Object.freeze([
  ...CLINICAL_OPERATIONS_ROLES,
  "principal_investigator",
  "trial_coordinator",
  "safety_reviewer",
  "safety_officer",
  "sponsor_mm",
  "medical_monitor",
  "unblinded_statistician",
  "sponsor_statistician",
  "pharmacist",
  "auditor",
  "tmf_auditor",
]);
export const ATLAS_SPONSOR_MONITORING_ROLES: readonly string[] = Object.freeze([
  "cra",
  "monitor",
  "data_manager",
  "sponsor_admin",
  "unblinded_statistician",
]);
export const ATLAS_SITE_ONLY_ROLES: readonly string[] = Object.freeze([
  "site_investigator",
  "crc",
  "trial_coordinator",
  "pharmacist",
]);
const uniqRoles = (...lists: (readonly string[])[]): readonly string[] =>
  Object.freeze([...new Set(lists.flat())]);

export const ATLAS_AUDITOR_ROLES = Object.freeze(["auditor", "tmf_auditor"]);
export const STAFF_HUB_ROLES = uniqRoles(STUDY_CLOSEOUT_READ_ROLES, [
  "safety_physician",
  "qppv",
  "qppv_officer",
  "qualified_person_pv",
  "sponsor_pv_officer",
  "sponsor_medical_monitor",
]);
export const BEACON_ADMIN_ROLES = uniqRoles(
  DESIGNER_ADMIN_ROLES,
  CLINICAL_OPERATIONS_ROLES
);

export const STAFF_PRODUCT_DEFINITIONS: readonly StaffProductDefinition[] =
  Object.freeze([
    Object.freeze({
      id: "blueprint" as const,
      label: "Blueprint",
      namespace: "/blueprint",
      defaultPath: "/blueprint/studies",
      defaultRouteName: "study",
      accentToken: "--color-cadence-blueprint",
      description:
        "Protocol and study design, USDM compilation, and amendments",
      requiredRoles: STAFF_HUB_ROLES,
    }),
    Object.freeze({
      id: "folio" as const,
      label: "Folio",
      namespace: "/folio",
      defaultPath: "/folio/ecrf",
      defaultRouteName: "folio-ecrf",
      accentToken: "--color-cadence-folio",
      description: "Electronic data capture, eCRF, queries, SDV, and coding",
      requiredRoles: uniqRoles(ECRF_ROUTE_ROLES, DESIGNER_ADMIN_ROLES),
    }),
    Object.freeze({
      id: "atlas" as const,
      label: "Atlas",
      namespace: "/atlas",
      defaultPath: "/atlas/ctms",
      defaultRouteName: "atlas-ctms",
      accentToken: "--color-cadence-atlas",
      description:
        "Site activation, greenlight, monitoring, trial documents, and tickets",
      requiredRoles: uniqRoles(
        CTMS_ROUTE_ROLES,
        SSU_ROUTE_ROLES,
        ETMF_ROUTE_ROLES
      ),
    }),
    Object.freeze({
      id: "beacon" as const,
      label: "Beacon",
      namespace: "/beacon-admin",
      defaultPath: "/beacon-admin/icf-builder",
      defaultRouteName: "beacon-icf-builder",
      accentToken: "--color-cadence-beacon",
      description:
        "Informed consent authoring, decentralized visits, and lay summaries",
      requiredRoles: BEACON_ADMIN_ROLES,
    }),
    Object.freeze({
      id: "assure" as const,
      label: "Assure",
      namespace: "/assure",
      defaultPath: "/assure/quality",
      defaultRouteName: "assure-quality",
      accentToken: "--color-cadence-assure",
      description:
        "Quality management, CAPA, SOP knowledge, and inspection readiness",
      requiredRoles: uniqRoles(QUALITY_ROLES, AUDIT_ROLES, STAFF_HUB_ROLES),
    }),
  ]);
