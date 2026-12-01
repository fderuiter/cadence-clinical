import { requestGatewayJson } from "./gatewayTransport";
import type { components } from "./generated/knowledge";

type Schemas = components["schemas"];

export type TrainingCurriculum = Schemas["Knowledge_TrainingCurriculumDto"];
export type TrainingModule = Schemas["Knowledge_TrainingModuleDto"];
export type TrainingQuizQuestion = Schemas["Knowledge_TrainingQuizQuestionDto"];
export type TrainingQuizOption = Schemas["Knowledge_TrainingQuizOptionDto"];
export type TrainingAssignment = Schemas["Knowledge_TrainingAssignmentDto"];
export type StudyStaffGrant = Schemas["Knowledge_StudyStaffGrantDto"];
export type CreateTrainingCurriculumPayload =
  Schemas["Knowledge_CreateTrainingCurriculumRequest"];
export type CompleteTrainingAssignmentPayload =
  Schemas["Knowledge_CompleteTrainingAssignmentRequest"];
export type CompleteTrainingAssignmentResponse =
  Schemas["Knowledge_CompleteTrainingAssignmentResponse"];

export interface CurriculumQueryParams {
  study_id?: string;
  protocol_version?: string;
}

export interface StudyStaffQueryParams {
  study_id: string;
  site_id?: string;
}

export interface AssignmentQueryParams {
  study_id?: string;
  site_id?: string;
  user_id?: string;
  status?: string;
}

export interface BatchAssignCurriculumPayload {
  curriculum_id: string;
  study_id: string;
  site_ids?: string[] | null;
  roles?: string[] | null;
  target_personnel_ids?: string[] | null;
  reason_for_change?: string | null;
}

/**
 * Typed client for the .NET Knowledge protocol training & qualification service,
 * generated from docs/openapi/knowledge_openapi.json.
 */
export const trainingApi = {
  listCurricula(
    params: CurriculumQueryParams = {}
  ): Promise<TrainingCurriculum[]> {
    return requestGatewayJson<TrainingCurriculum[]>(
      "/api/v1/training/curricula",
      {
        params: {
          study_id: params.study_id,
          protocol_version: params.protocol_version,
        },
      }
    );
  },

  createCurriculum(
    payload: CreateTrainingCurriculumPayload
  ): Promise<TrainingCurriculum> {
    const reason =
      payload.reason_for_change?.trim() ||
      `Author protocol training curriculum ${payload.title}`;
    return requestGatewayJson<TrainingCurriculum>(
      "/api/v1/training/curricula",
      {
        method: "POST",
        body: {
          ...payload,
          reason_for_change: reason,
        },
        changeReason: reason,
      }
    );
  },

  getCurriculum(curriculumId: string): Promise<TrainingCurriculum> {
    return requestGatewayJson<TrainingCurriculum>(
      `/api/v1/training/curricula/${encodeURIComponent(curriculumId)}`
    );
  },

  batchAssignCurriculum(
    payload: BatchAssignCurriculumPayload
  ): Promise<Schemas["Knowledge_BatchAssignmentResponse"]> {
    return requestGatewayJson<Schemas["Knowledge_BatchAssignmentResponse"]>(
      "/api/v1/training/curricula/batch-assign",
      {
        method: "POST",
        body: {
          curriculum_id: payload.curriculum_id,
          study_id: payload.study_id,
          site_ids: payload.site_ids ?? null,
          roles: payload.roles ?? null,
          target_personnel_ids: payload.target_personnel_ids ?? null,
          reason_for_change: payload.reason_for_change ?? null,
        },
        changeReason: payload.reason_for_change || undefined,
      }
    );
  },

  listStudyStaff(params: StudyStaffQueryParams): Promise<StudyStaffGrant[]> {
    return requestGatewayJson<StudyStaffGrant[]>(
      "/api/v1/training/study-staff",
      {
        params: {
          study_id: params.study_id,
          site_id: params.site_id,
        },
      }
    );
  },

  listAssignments(
    params: AssignmentQueryParams = {}
  ): Promise<TrainingAssignment[]> {
    return requestGatewayJson<TrainingAssignment[]>(
      "/api/v1/training/assignments",
      {
        params: {
          study_id: params.study_id,
          site_id: params.site_id,
          user_id: params.user_id,
          status: params.status,
        },
      }
    );
  },

  getAssignmentDetail(assignmentId: string): Promise<TrainingAssignment> {
    return requestGatewayJson<TrainingAssignment>(
      `/api/v1/training/assignments/${encodeURIComponent(assignmentId)}`
    );
  },

  completeAssignment(
    assignmentId: string,
    payload: CompleteTrainingAssignmentPayload,
    sigToken: string
  ): Promise<CompleteTrainingAssignmentResponse> {
    const reason =
      payload.signature_payload.reason_for_change?.trim() ||
      "21 CFR Part 11 protocol training qualification attestation";
    return requestGatewayJson<CompleteTrainingAssignmentResponse>(
      `/api/v1/training/assignments/${encodeURIComponent(assignmentId)}/complete`,
      {
        method: "POST",
        body: {
          quiz_answers: payload.quiz_answers ?? null,
          time_spent_seconds: payload.time_spent_seconds ?? null,
          signature_payload: {
            meaning: payload.signature_payload.meaning,
            reason_for_change: reason,
          },
        },
        changeReason: reason,
        sigToken,
      }
    );
  },
};
