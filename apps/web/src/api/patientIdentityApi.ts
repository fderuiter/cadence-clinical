import { buildMutationHeaders } from "ui/transport";
import { requestGatewayJson } from "./client";

export type CheckDigitAlgorithm = "None" | "Luhn" | "Mod10" | "Verhoeff";
export type IdentifierUniquenessScope = "Global" | "Location" | "None";

export interface IdentifierTypePolicy {
  id: string;
  tenant_id: string;
  code: string;
  display_name: string;
  regex_pattern: string | null;
  check_digit_algorithm: CheckDigitAlgorithm;
  uniqueness_scope: IdentifierUniquenessScope;
  min_search_length: number;
  is_required_for_registration: boolean;
  is_active: boolean;
}

export interface IdentifierTypeListResponse {
  items: IdentifierTypePolicy[];
}

export interface RegisterPatientIdentifierInput {
  identifier_type_id: string;
  value: string;
  location_id?: string | null;
  is_preferred: boolean;
}

export interface RegisterPatientRequest {
  participant_id?: string | null;
  given_name: string;
  family_name: string;
  birth_date?: string | null;
  email?: string | null;
  phone?: string | null;
  identifiers: RegisterPatientIdentifierInput[];
  reason: string;
}

export interface RegisteredPatientIdentifier {
  identifier_id: string;
  identifier_type_id: string;
  identifier_type_code: string;
  location_id: string | null;
  is_preferred: boolean;
  is_voided: boolean;
}

export interface RegisteredPatientIdentity {
  participant_id: string;
  preferred_identifier_id: string | null;
  identifiers: RegisteredPatientIdentifier[];
}

export interface PatientIdentifierSummary {
  identifier_id: string;
  identifier_type_id: string;
  identifier_type_code: string;
  identifier_type_name: string;
  location_id: string | null;
  is_preferred: boolean;
  value: string | null;
}

export interface PatientSearchCandidate {
  participant_id: string;
  participant_ref: string;
  display_name: string | null;
  preferred_identifier: PatientIdentifierSummary | null;
  active_identifier_count: number;
}

export interface PatientSearchResponse {
  items: PatientSearchCandidate[];
  total_distinct_patients: number;
  limit: number;
  identity_revealed: boolean;
}

export interface PatientSearchParams {
  q: string;
  identifierType?: string;
  locationId?: string;
  limit?: number;
}

export function createIdempotencyKey(prefix = "patient"): string {
  const random =
    typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
      ? crypto.randomUUID()
      : `${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
  return `${prefix}-${random}`;
}

export const patientIdentityApi = {
  async listIdentifierTypes(): Promise<IdentifierTypePolicy[]> {
    const response = await requestGatewayJson<IdentifierTypeListResponse>(
      "/api/v1/kernel/identifier-types",
      { method: "GET" }
    );
    return Array.isArray(response?.items) ? response.items : [];
  },

  async registerPatient(
    payload: RegisterPatientRequest,
    options?: { idempotencyKey?: string }
  ): Promise<RegisteredPatientIdentity> {
    const idempotencyKey =
      options?.idempotencyKey?.trim() ||
      createIdempotencyKey("register-patient");
    const headers = buildMutationHeaders(payload.reason, idempotencyKey);
    return requestGatewayJson<RegisteredPatientIdentity>(
      "/api/v1/kernel/patients",
      {
        method: "POST",
        headers,
        body: JSON.stringify(payload),
      }
    );
  },

  async searchPatients(
    params: PatientSearchParams,
    signal?: AbortSignal
  ): Promise<PatientSearchResponse> {
    const search = new URLSearchParams();
    search.set("q", params.q.trim());
    if (params.identifierType) {
      search.set("identifierType", params.identifierType);
    }
    if (params.locationId) {
      search.set("locationId", params.locationId);
    }
    if (typeof params.limit === "number") {
      search.set("limit", String(params.limit));
    }
    return requestGatewayJson<PatientSearchResponse>(
      `/api/v1/kernel/patients/search?${search.toString()}`,
      {
        method: "GET",
        signal,
      }
    );
  },
};
