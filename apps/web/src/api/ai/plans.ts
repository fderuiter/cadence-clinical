import { createOpenApiClient, unwrapResponse } from "../client";
import type { components, paths } from "../generated/intelligence";

/**
 * Stored agent plans (ADR-2633 §4.7): the plan a kernel Proposal points at, served by the governed agent runtime with
 * its hash verified as read and every object it cites titled or masked for the reader (ADR-2471).
 */
type IntelligenceSchemas = components["schemas"];

export type AgentPlan = IntelligenceSchemas["Intelligence_AgentPlanResponse"];
export type AgentPlanNode =
  IntelligenceSchemas["Intelligence_AgentPlanNodeResponse"];
export type AgentPlanClaim =
  IntelligenceSchemas["Intelligence_AgentPlanClaimResponse"];

const intelligenceClient = createOpenApiClient<paths>();

export const aiPlansApi = {
  /**
   * One stored plan (GET /api/v1/ai/plans/{planRef}). Rejects with an ApiError of status 403 when the reader may not
   * see its study and 404 when it is not a plan in the reader's tenant.
   */
  getPlan(planRef: string): Promise<AgentPlan> {
    const at = planRef.indexOf("@");
    return unwrapResponse(
      intelligenceClient.GET("/api/v1/ai/plans/{planRef}", {
        params: { path: { planRef: at < 0 ? planRef : planRef.slice(0, at) } },
      })
    );
  },
};
