import { computed, ref, type Ref } from "vue";
import type { AgentPlan, AgentPlanNode } from "../api/ai/plans";
import type { KernelProposal } from "../api/kernelApi";
import { AGENT_PLAN_MEDIA_TYPE, type PlanReviewState } from "../ai/proposals";

export type { AgentPlan, AgentPlanNode };

/**
 * The stored agent plan a proposal points at (ADR-2633 §4.7): read once the proposal is loaded, and judged verified
 * only when the server re-hashed its bytes and the hash is the one the proposal names. The plans client loads on
 * demand, so a proposal without an agent plan costs nothing.
 */
export function useProposalPlan(proposal: Ref<KernelProposal | null>) {
  const plan = ref<AgentPlan | null>(null);
  const state = ref<PlanReviewState>("none");
  const error = ref("");

  const isAgentPlan = computed(
    () =>
      Boolean(proposal.value?.plan?.ref) &&
      !proposal.value?.plan?.mask &&
      proposal.value?.plan?.media_type === AGENT_PLAN_MEDIA_TYPE
  );
  const riskClass = computed(() => plan.value?.header?.risk_class ?? null);

  function reset() {
    plan.value = null;
    state.value = "none";
    error.value = "";
  }

  async function load() {
    const planRef = proposal.value?.plan?.ref;
    if (!isAgentPlan.value || !planRef) return;
    state.value = "loading";
    try {
      const { aiPlansApi } = await import("../api/ai/plans");
      const loaded = await aiPlansApi.getPlan(planRef);
      plan.value = loaded;
      state.value =
        loaded.hash_verified &&
        loaded.content_hash === proposal.value?.plan?.content_hash
          ? "verified"
          : "unverified";
    } catch (e) {
      state.value = "unavailable";
      error.value = e instanceof Error ? e.message : String(e);
    }
  }

  return { plan, state, error, isAgentPlan, riskClass, reset, load };
}
