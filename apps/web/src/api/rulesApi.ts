import { requestGatewayJson } from "./client";
import { isDemoBuild } from "../utils/demoMode";

export interface StudyRuleNumericBounds {
  min?: number | null;
  max?: number | null;
  answer_type?: string | null;
}

export interface StudyRuleEdge {
  rule_id: string;
  type: string;
  target_field: string;
  dependencies: string[];
}

export interface StudyRulePayload {
  type: string;
  condition: unknown;
  target_field: string | null;
  target_form: string | null;
  action: string | null;
  query_message: string | null;
  known_field_ids?: string[] | null;
  numeric_bounds?: StudyRuleNumericBounds | null;
  dependencies?: string[] | null;
  existing_rules?: StudyRuleEdge[] | null;
}

export interface StudyRuleDiagnostic {
  item_id: string;
  rule_type: string;
  severity: string;
  message: string;
  line_number?: number | null;
  cycle_path?: string | null;
}

export interface StudyRulePreviewResponse {
  valid?: boolean;
  xpath: string;
  failures?: unknown[];
  circular_cycles?: string[];
  diagnostics?: StudyRuleDiagnostic[];
  topological_order?: string[];
}

export const rulesApi = {
  listStudyRules<T = Record<string, unknown>>(
    studyId = "study_1",
    changeReason?: string
  ): Promise<T[]> {
    return requestGatewayJson<T[]>(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules`,
      {
        changeReason,
      }
    );
  },

  validateStudyRule(
    studyId: string,
    payload: StudyRulePayload,
    changeReason = "Rule compilation preview"
  ): Promise<StudyRulePreviewResponse> {
    const endpoint = isDemoBuild()
      ? `/api/v1/studies/${encodeURIComponent(studyId)}/rules/validate`
      : "/api/v1/blueprint/rules/validate";
    return requestGatewayJson<StudyRulePreviewResponse>(endpoint, {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  previewStudyRule(
    studyId: string,
    payload: StudyRulePayload,
    changeReason = "Rule compilation preview"
  ): Promise<StudyRulePreviewResponse> {
    const endpoint = isDemoBuild()
      ? `/api/v1/studies/${encodeURIComponent(studyId)}/rules/preview`
      : "/api/v1/blueprint/rules/preview";
    return requestGatewayJson<StudyRulePreviewResponse>(endpoint, {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  createStudyRule<T = Record<string, unknown>>(
    studyId: string,
    payload: StudyRulePayload,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules`,
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
  },

  updateStudyRule<T = Record<string, unknown>>(
    studyId: string,
    ruleId: string,
    payload: StudyRulePayload,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules/${encodeURIComponent(ruleId)}`,
      {
        method: "PUT",
        body: payload,
        changeReason,
      }
    );
  },

  deleteStudyRule(
    studyId: string,
    ruleId: string,
    changeReason: string
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules/${encodeURIComponent(ruleId)}`,
      {
        method: "DELETE",
        changeReason,
      }
    );
  },
};
