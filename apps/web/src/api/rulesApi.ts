import { requestGatewayJson } from "./client";

export interface StudyRulePayload {
  type: string;
  condition: unknown;
  target_field: string | null;
  target_form: string | null;
  action: string | null;
  query_message: string | null;
}

export interface StudyRulePreviewResponse {
  xpath: string;
  failures?: unknown[];
  circular_cycles?: string[];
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
  ): Promise<unknown> {
    return requestGatewayJson(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules/validate`,
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
  },

  previewStudyRule(
    studyId: string,
    payload: StudyRulePayload,
    changeReason = "Rule compilation preview"
  ): Promise<StudyRulePreviewResponse> {
    return requestGatewayJson<StudyRulePreviewResponse>(
      `/api/v1/studies/${encodeURIComponent(studyId)}/rules/preview`,
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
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
