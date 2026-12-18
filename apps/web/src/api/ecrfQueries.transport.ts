import { buildMutationHeaders } from "ui/transport";
import { createOpenApiClient, unwrapResponse } from "./client";
import type { paths } from "./generated/execution_forms";
import type {
  EscalateStudyQueries,
  FormQueryAction,
  FormQueryAgingDigestResponse,
  FormQueryEscalationPassResponse,
  FormQueryReadOptions,
  FormQueryResponse,
  FormQueryTemporalFilters,
  FormQueryTransition,
  FormSdvAlertResponse,
  QueryReadOptions,
  RaiseFormQuery,
  ReassignFormQuery,
  SdvAlertFilters,
  StudyQueryDigestFilters,
  StudyQueryFilters,
} from "./ecrfQueriesApi";

interface TemporalQueryParams {
  as_of?: string;
  valid_at?: string;
  known_at?: string;
}

const client = createOpenApiClient<paths>();
const writeHeaders = buildMutationHeaders;

function toTemporalQuery(
  temporal?: FormQueryTemporalFilters
): TemporalQueryParams {
  if (!temporal) return {};
  return {
    ...(temporal.asOf?.trim() ? { as_of: temporal.asOf.trim() } : {}),
    ...(temporal.validAt?.trim() ? { valid_at: temporal.validAt.trim() } : {}),
    ...(temporal.knownAt?.trim() ? { known_at: temporal.knownAt.trim() } : {}),
  };
}

export function executeRaiseFormQuery({
  formId,
  observationId,
  revision,
  itemId,
  text,
  queryId,
  ownerRole,
  priority,
  assignee,
  reason,
  idempotencyKey,
}: RaiseFormQuery): Promise<FormQueryResponse> {
  return unwrapResponse(
    client.POST("/api/v1/execution/forms/{formId}/queries", {
      params: { path: { formId } },
      body: {
        observation_id: observationId ?? null,
        revision: revision ?? null,
        ...(itemId ? { item_id: itemId } : {}),
        text,
        query_id: queryId ?? null,
        ...(ownerRole ? { owner_role: ownerRole } : {}),
        ...(priority ? { priority } : {}),
        ...(assignee ? { assignee } : {}),
      },
      headers: writeHeaders(reason, idempotencyKey),
    })
  );
}

export function executeListQueriesForForm(
  formId: string,
  options?: FormQueryReadOptions
): Promise<FormQueryResponse[]> {
  const query = toTemporalQuery(options);
  return unwrapResponse(
    client.GET("/api/v1/execution/forms/{formId}/queries", {
      params: {
        path: { formId },
        ...(Object.keys(query).length > 0 ? { query } : {}),
      },
      ...(options?.signal ? { signal: options.signal } : {}),
    })
  );
}

export function executeListQueriesForEnrollment(
  enrollmentId: string,
  options?: FormQueryReadOptions
): Promise<FormQueryResponse[]> {
  return unwrapResponse(
    client.GET("/api/v1/execution/forms/queries", {
      params: {
        query: {
          enrollment_id: enrollmentId,
          ...toTemporalQuery(options),
        },
      },
      ...(options?.signal ? { signal: options.signal } : {}),
    })
  );
}

export function executeListQueriesForStudy(
  studyId: string,
  filters: StudyQueryFilters = {},
  options?: QueryReadOptions
): Promise<FormQueryResponse[]> {
  return unwrapResponse(
    client.GET("/api/v1/execution/forms/queries", {
      params: {
        query: {
          study_id: studyId,
          status: filters.status || undefined,
          owner: filters.owner || undefined,
          origin: filters.origin || undefined,
          priority: filters.priority || undefined,
          escalated:
            typeof filters.escalated === "boolean"
              ? filters.escalated
              : undefined,
          assignee: filters.assignee?.trim() || undefined,
          site: filters.site?.trim() || undefined,
          participant: filters.participant?.trim() || undefined,
          value_changed:
            typeof filters.valueChanged === "boolean"
              ? filters.valueChanged
              : undefined,
          ...toTemporalQuery(filters),
          limit: filters.limit,
          offset: filters.offset,
        },
      },
      ...(options?.signal ? { signal: options.signal } : {}),
    })
  );
}

export function executeTransitionFormQuery(
  action: FormQueryAction,
  {
    formId,
    queryId,
    text,
    assignee,
    reason,
    idempotencyKey,
  }: FormQueryTransition
): Promise<FormQueryResponse> {
  const headers = writeHeaders(reason, idempotencyKey);
  if (action === "answer" || action === "reopen") {
    const path =
      action === "answer"
        ? "/api/v1/execution/forms/{formId}/queries/{queryId}/answer"
        : "/api/v1/execution/forms/{formId}/queries/{queryId}/reopen";
    const trimmedAssignee = assignee?.trim() || undefined;
    return unwrapResponse(
      client.POST(path, {
        params: { path: { formId, queryId } },
        body: {
          text: text ?? "",
          ...(trimmedAssignee ? { assignee: trimmedAssignee } : {}),
        },
        headers,
      })
    );
  }

  const path =
    action === "close"
      ? "/api/v1/execution/forms/{formId}/queries/{queryId}/close"
      : "/api/v1/execution/forms/{formId}/queries/{queryId}/cancel";
  const trimmedNote = text?.trim() ?? "";
  const body =
    trimmedNote && trimmedNote !== reason.trim()
      ? { text: trimmedNote }
      : undefined;
  return unwrapResponse(
    client.POST(path, {
      params: { path: { formId, queryId } },
      ...(body ? { body } : {}),
      headers,
    })
  );
}

export function executeReassignFormQuery({
  formId,
  queryId,
  assignee,
  ownerRole,
  text,
  note,
  reason,
  idempotencyKey,
}: ReassignFormQuery): Promise<FormQueryResponse> {
  const trimmedAssignee = assignee?.trim() ?? "";
  const trimmedNote = (text ?? note)?.trim() ?? "";
  return unwrapResponse(
    client.POST("/api/v1/execution/forms/{formId}/queries/{queryId}/reassign", {
      params: { path: { formId, queryId } },
      body: {
        assignee: trimmedAssignee || null,
        ...(ownerRole ? { owner_role: ownerRole } : {}),
        ...(trimmedNote ? { text: trimmedNote } : {}),
      },
      headers: writeHeaders(reason, idempotencyKey),
    })
  );
}

export function executeListQueryDigests(
  studyId: string,
  filters: StudyQueryDigestFilters = {},
  options?: QueryReadOptions
): Promise<FormQueryAgingDigestResponse[]> {
  return unwrapResponse(
    client.GET("/api/v1/execution/forms/queries/digests", {
      params: {
        query: {
          study_id: studyId,
          site: filters.site?.trim() || undefined,
          recipient_role: filters.recipientRole?.trim() || undefined,
        },
      },
      ...(options?.signal ? { signal: options.signal } : {}),
    })
  );
}

export function executeEscalateStudyQueries({
  studyId,
  reason,
  idempotencyKey,
}: EscalateStudyQueries): Promise<FormQueryEscalationPassResponse> {
  return unwrapResponse(
    client.POST("/api/v1/execution/forms/queries/escalate", {
      params: {
        query: {
          study_id: studyId,
        },
      },
      headers: writeHeaders(reason, idempotencyKey),
    })
  );
}

export function executeListSdvAlerts(
  filters: SdvAlertFilters,
  options?: QueryReadOptions
): Promise<FormSdvAlertResponse[]> {
  const trimmedStudyCode = filters.studyCode?.trim() || undefined;
  return unwrapResponse(
    client.GET("/api/v1/execution/forms/sdv-alerts", {
      params: {
        query: {
          ...(filters.studyId ? { study_id: filters.studyId } : {}),
          ...(trimmedStudyCode ? { study_code: trimmedStudyCode } : {}),
          ...(filters.enrollmentId
            ? { enrollment_id: filters.enrollmentId }
            : {}),
        },
      },
      ...(options?.signal ? { signal: options.signal } : {}),
    })
  );
}
