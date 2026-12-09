<template>
  <div id="proposal-plan" class="plan" aria-live="polite">
    <p v-if="state === 'loading'" id="proposal-plan-status" role="status">
      Loading the stored plan…
    </p>
    <div
      v-else-if="state === 'unavailable'"
      id="proposal-plan-status"
      role="alert"
    >
      <p>The stored plan couldn't be read right now.</p>
      <SupportDetails v-if="error" :detail="error" />
    </div>

    <template v-if="plan">
      <p
        id="proposal-plan-verification"
        class="verification"
        :data-verified="plan.hash_verified"
        :role="plan.hash_verified ? undefined : 'alert'"
      >
        {{
          plan.hash_verified
            ? "Verified: the stored plan still matches the digest the proposal names."
            : "Changed: the stored plan no longer matches its digest. Do not approve it."
        }}
      </p>

      <dl v-if="plan.header" class="plan-header">
        <dt>Task</dt>
        <dd id="proposal-plan-task">
          {{ taskWords(plan.header.task_key) }}, version
          {{ plan.header.task_version }}
        </dd>
        <dt>Risk class</dt>
        <dd id="proposal-plan-risk">
          {{ plan.header.risk_class ?? "Not recorded" }}
        </dd>
        <dt>Model</dt>
        <dd class="mono">{{ plan.header.model_id }}</dd>
        <dt>Written</dt>
        <dd>{{ when(plan.header.created_at) }}</dd>
      </dl>

      <p v-if="plan.intent" id="proposal-plan-intent">
        <strong>Intent:</strong> {{ plan.intent }}
      </p>

      <h4 id="proposal-plan-claims-title">What it found, and where</h4>
      <ol
        id="proposal-plan-claims"
        class="claims"
        aria-labelledby="proposal-plan-claims-title"
      >
        <li
          v-for="(claim, claimIdx) in plan.claims"
          :key="claimIdx"
          class="claim"
        >
          <p class="claim-text">{{ claim.text }}</p>
          <p class="citations">
            <span class="label">Cited:</span>
            <template
              v-for="(citation, citationIdx) in claim.citations"
              :key="citationIdx"
            >
              <span v-if="citation.mask || !citation.ref" class="masked">
                {{ hiddenWords(citation) }}
              </span>
              <NodeRefChip
                v-else
                :node-ref="citation.ref"
                :fallback-title="
                  citation.title ?? formatKindTitle(citation.ref)
                "
                :resolve-remotely="!citation.title"
                include-kind
              />
            </template>
          </p>
          <ul v-if="claim.values.length" class="values">
            <li v-for="(value, valueIdx) in claim.values" :key="valueIdx">
              <template v-if="value.mask">
                A value from a record hidden from you ({{
                  planMaskWords(value.mask)
                }})
              </template>
              <template v-else>Value read: {{ value.display }}</template>
            </li>
          </ul>
        </li>
      </ol>
      <p v-if="!plan.claims.length" class="note">
        The plan makes no claims that passed the citation check.
      </p>

      <template v-if="plan.affected.length">
        <h4 id="proposal-plan-affected-title">What it would change</h4>
        <ul
          id="proposal-plan-affected"
          class="plain"
          aria-labelledby="proposal-plan-affected-title"
        >
          <li v-for="(node, nodeIdx) in plan.affected" :key="nodeIdx">
            <span v-if="node.mask || !node.ref" class="masked">
              {{ hiddenWords(node) }}
            </span>
            <NodeRefChip
              v-else
              :node-ref="node.ref"
              :fallback-title="node.title ?? formatKindTitle(node.ref)"
              :resolve-remotely="!node.title"
              include-kind
            />
          </li>
        </ul>
      </template>

      <p v-if="plan.dropped.length" id="proposal-plan-dropped" class="note">
        The citation check removed {{ plan.dropped.length }}
        {{ plan.dropped.length === 1 ? "item" : "items" }} the agent wrote ({{
          droppedWords
        }}); removed text is never shown.
      </p>
      <p id="proposal-plan-reads" class="note">
        The agent made {{ plan.tool_calls.length }}
        {{ plan.tool_calls.length === 1 ? "read" : "reads" }} as the person who
        asked for it{{ failedReads ? `, ${failedReads} of them refused` : "" }}.
      </p>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import type {
  AgentPlan,
  AgentPlanNode,
} from "../../composables/useProposalPlan";
import type { PlanReviewState } from "../../ai/proposals";
import { formatKindInline, formatKindTitle } from "../../canvas/nodeResolver";
import NodeRefChip from "../canvas/NodeRefChip.vue";
import SupportDetails from "../canvas/SupportDetails.vue";

/**
 * The stored plan a proposal points at, as the reviewer reads it (ADR-2633 §4.7, ADR-2635): its verification against
 * the digest, the task configuration and model that wrote it, each claim with its citations as clickable, titled
 * objects, and the objects it would change. An object the reviewer may not see keeps its place with its mask, and
 * text the citation check removed is counted, never shown.
 */
const props = defineProps<{
  plan: AgentPlan | null;
  state: PlanReviewState;
  error?: string;
}>();

const DROP_WORDS: Record<string, string> = {
  empty: "empty",
  uncited: "no citation",
  citation_invalid: "an invalid citation",
  citation_not_read: "a citation the agent never read",
  value_not_cited: "a value without a citation",
  value_not_read: "a value the agent never read",
  value_mismatch: "a value that differs from the record",
  affected_not_read: "a change to a record the agent never read",
};

const droppedWords = computed(() => {
  const reasons = new Set(
    (props.plan?.dropped ?? []).map((d) => DROP_WORDS[d.reason] ?? "failed")
  );
  return [...reasons].join(", ");
});

const failedReads = computed(
  () => (props.plan?.tool_calls ?? []).filter((t) => t.error_code).length
);

function planMaskWords(mask: string | null | undefined): string {
  switch (mask) {
    case "blinded":
      return "blinded";
    case "identity_vault":
      return "identity protected";
    default:
      return "not permitted";
  }
}

function hiddenWords(node: AgentPlanNode): string {
  const kind = node.kind ? formatKindInline(node.kind) : "record";
  return `Hidden ${kind} (${planMaskWords(node.mask)})`;
}

function taskWords(key: string): string {
  const words = key.replace(/[._]/g, " ").trim();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

function when(value: string | null | undefined): string {
  if (!value) return "Not recorded";
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? value
    : date.toLocaleString(undefined, {
        dateStyle: "medium",
        timeStyle: "short",
      });
}
</script>

<style scoped>
.plan {
  display: grid;
  gap: 8px;
}

.verification {
  padding: 6px 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  font-size: 0.88rem;
}

.verification[data-verified="false"] {
  border-color: var(--semantic-color-error);
  background: var(--semantic-color-error-bg-soft);
  color: var(--semantic-color-error-text-dark);
  font-weight: 600;
}

.plan-header {
  display: grid;
  grid-template-columns: minmax(min(100%, 7rem), max-content) minmax(0, 1fr);
  gap: 2px 12px;
  margin: 0;
}

.plan-header dt {
  color: var(--neutral-dark);
}

.mono {
  font-family: var(--semantic-font-mono);
  font-size: 0.85rem;
  overflow-wrap: anywhere;
}

h4 {
  margin: 6px 0 2px;
  font-size: 0.92rem;
}

.claims,
.plain {
  margin: 0;
  padding-left: 1.2rem;
}

.claim {
  padding: 4px 0;
}

.claim-text {
  margin: 0 0 2px;
}

.citations {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 8px;
  align-items: baseline;
  margin: 0;
  font-size: 0.85rem;
}

.label {
  color: var(--neutral-dark);
}

.values {
  margin: 2px 0 0;
  padding-left: 1rem;
  font-size: 0.85rem;
}

.masked {
  color: var(--neutral-dark);
  font-style: italic;
}

.note {
  color: var(--neutral-dark);
  font-size: 0.85rem;
}
</style>
