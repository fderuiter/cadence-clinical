import { buildAuditHeaders } from "ui";
import {
  createOpenApiClient,
  requestGatewayJson,
  unwrapResponse,
} from "./client";
import type { paths as ExecutionPaths } from "./generated/execution";

const executionClient = createOpenApiClient<ExecutionPaths>();

export const codingApi = {
  listAssignments<T = Record<string, unknown>>(
    queryString = "",
    changeReason = "Fetch medical coding assignments queue"
  ): Promise<T[]> {
    const suffix = queryString ? `?${queryString.replace(/^\?/, "")}` : "";
    return requestGatewayJson<T[]>(
      `/api/v1/execution/coding/assignments${suffix}`,
      {
        changeReason,
      }
    );
  },

  searchDictionary<T = Record<string, unknown>>(params: {
    dictionaryType: string;
    term: string;
    version?: string;
    targetLevel?: string;
    changeReason?: string;
  }): Promise<T> {
    const dictTypeUpper = (params.dictionaryType || "MEDDRA").toUpperCase();
    let url: string;
    if (dictTypeUpper === "MEDDRA") {
      const search = new URLSearchParams({
        term: params.term.trim(),
        version: params.version || "26.0",
      });
      if (params.targetLevel) {
        search.append("target_level", params.targetLevel);
      }
      url = `/api/v1/dictionaries/meddra/code?${search.toString()}`;
    } else {
      const search = new URLSearchParams({
        term: params.term.trim(),
        version: params.version || "2024-03",
      });
      url = `/api/v1/dictionaries/whodrug/code?${search.toString()}`;
    }

    return requestGatewayJson<T>(url, {
      changeReason:
        params.changeReason ||
        `Dictionary search ${dictTypeUpper} for "${params.term}"`,
    });
  },

  applyAssignmentAction<T = Record<string, unknown>>(
    assignmentId: string,
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/execution/coding/assignments/${encodeURIComponent(assignmentId)}/action`,
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
  },

  batchAssignCoding<T = Record<string, unknown>>(
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      "/api/v1/execution/coding/assignments/batch-assign",
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
  },

  raiseAssignmentQuery<T = Record<string, unknown>>(
    assignmentId: string,
    payload: Record<string, unknown>,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>(
      `/api/v1/execution/coding/assignments/${encodeURIComponent(assignmentId)}/raise-query`,
      {
        method: "POST",
        body: payload,
        changeReason,
      }
    );
  },

  runImpactAnalysis<T = Record<string, unknown>>(
    payload: { dictionary_type: string; new_version: string },
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/execution/coding/impact-analysis", {
      method: "POST",
      body: payload,
      changeReason,
    });
  },

  validateSynonymFile<T = Record<string, unknown>>(
    formData: FormData,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/execution/coding/synonyms/validate", {
      method: "POST",
      body: formData,
      changeReason,
    });
  },

  importSynonymFile<T = Record<string, unknown>>(
    formData: FormData,
    changeReason: string
  ): Promise<T> {
    return requestGatewayJson<T>("/api/v1/execution/coding/synonyms/import", {
      method: "POST",
      body: formData,
      changeReason,
    });
  },

  listActiveSynonymRules<T = Record<string, unknown>>(
    studyId?: string | null,
    changeReason = "Fetch active synonym rules"
  ): Promise<T[]> {
    return unwrapResponse(
      executionClient.GET("/api/v1/execution/coding/synonyms", {
        params: studyId ? { query: { studyId } } : undefined,
        headers: buildAuditHeaders({ changeReason }),
      })
    ) as unknown as Promise<T[]>;
  },

  listSynonymImportJobs<T = Record<string, unknown>>(
    studyId?: string | null,
    changeReason = "Fetch bulk synonym import job audit history"
  ): Promise<T[]> {
    return unwrapResponse(
      executionClient.GET("/api/v1/execution/coding/synonyms/jobs", {
        params: studyId ? { query: { studyId } } : undefined,
        headers: buildAuditHeaders({ changeReason }),
      })
    ) as unknown as Promise<T[]>;
  },

  deactivateSynonymRule<T = Record<string, unknown>>(
    ruleId: string,
    reasonForChange?: string
  ): Promise<T> {
    const changeReason = reasonForChange || `Deactivate synonym rule ${ruleId}`;
    if (reasonForChange) {
      const search = new URLSearchParams({
        reason_for_change: reasonForChange,
      });
      return requestGatewayJson<T>(
        `/api/v1/execution/coding/synonyms/${encodeURIComponent(ruleId)}?${search.toString()}`,
        {
          method: "DELETE",
          changeReason,
        }
      );
    }
    return unwrapResponse(
      executionClient.DELETE("/api/v1/execution/coding/synonyms/{id}", {
        params: { path: { id: ruleId } },
        headers: buildAuditHeaders({ changeReason }),
      })
    ) as unknown as Promise<T>;
  },
};
