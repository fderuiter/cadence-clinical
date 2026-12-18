<template>
  <form
    id="proposal-approve-form"
    class="decision-approve"
    aria-labelledby="proposal-approve-title"
    @submit.prevent="startSigning"
  >
    <h4 id="proposal-approve-title">Approve with your signature</h4>
    <p id="proposal-approve-meaning" class="note">
      Your electronic signature is bound to this proposal's verification digest
      and recorded with your reason. It means you approve the proposal; it does
      not carry out its plan.
    </p>
    <label class="confirm">
      <input
        id="proposal-approve-meaning-confirm"
        v-model="meaningConfirmed"
        type="checkbox"
      />
      I have reviewed this proposal and its sources, and my signature means:
      Approved.
    </label>
    <label for="proposal-approve-reason">Reason for approving</label>
    <textarea
      id="proposal-approve-reason"
      v-model="reason"
      rows="2"
      maxlength="2000"
      required
      aria-describedby="proposal-approve-blockers"
      placeholder="Why it is correct (recorded with your signature)"
    />
    <ClinicalGatedAction
      :permitted="!blockers.length && !busy"
      :reason="blockers.map((b) => b.text).join(' ')"
      inline
    >
      <template #default="{ permitted }">
        <button
          id="btn-approve-proposal"
          type="submit"
          class="btn btn-primary"
          :aria-disabled="permitted ? undefined : 'true'"
          aria-describedby="proposal-approve-blockers"
        >
          Approve and sign
        </button>
      </template>
    </ClinicalGatedAction>
    <ul id="proposal-approve-blockers" class="blockers">
      <li v-for="blocker in blockers" :key="blocker.id">
        {{ blocker.text }}
      </li>
    </ul>
    <div v-if="error" id="proposal-approve-error" role="alert">
      <p>Proposal couldn't be approved right now.</p>
      <SupportDetails :detail="error" />
    </div>

    <SignatureCaptureModal
      v-if="signing && proposal.ref"
      :is-open="signing"
      :attestation="proposalAttestation"
      :username="signerUsername"
      :signer-name="signerFullName"
      :reasons="APPROVAL_MEANINGS"
      :action-url="actionUrl"
      :semantic-action="semanticAction"
      :on-sign="signWithToken"
      @cancel="signing = false"
      @success="onSigned"
    />
  </form>
</template>

<script setup lang="ts">
import { computed, watch } from "vue";
import { ClinicalGatedAction } from "ui/components";
import type { PlanReviewState } from "../../ai/proposals";
import {
  APPROVAL_MEANINGS,
  useProposalApproval,
  type KernelProposal,
} from "../../composables/useProposalApproval";
import {
  buildWorkspaceAttestation,
  formatShortRevisionLabel,
} from "../../features/signatures/attestation";
import { useAuthStore } from "../../stores/auth.js";
import { defineLazyOverlay } from "../../utils/lazyOverlay";
import SupportDetails from "../canvas/SupportDetails.vue";

const SignatureCaptureModal = defineLazyOverlay(
  () => import("../SignatureCaptureModal.vue")
);

/**
 * Approval of an open proposal as a 21 CFR Part 11 electronic signature (ADR-2489 §4.2, ADR-2635). The control stays
 * disabled, saying why, until every review rule is met, the meaning is confirmed and a reason is given.
 */
const props = defineProps<{
  proposal: KernelProposal;
  /** The signed-in person's actor id. */
  reviewer: string;
  /** Sources the reviewer has opened on the review screen. */
  opened: ReadonlySet<string>;
  planState: PlanReviewState;
  riskClass: string | null;
}>();
const emit = defineEmits<{ signed: [] }>();

const {
  meaningConfirmed,
  reason,
  error,
  busy,
  signing,
  blockers,
  actionUrl,
  semanticAction,
  reset,
  start: startSigning,
  signWithToken,
} = useProposalApproval({
  proposal: () => props.proposal,
  reviewer: () => props.reviewer,
  opened: () => props.opened,
  planState: () => props.planState,
  riskClass: () => props.riskClass,
});

const authStore = useAuthStore();
const signerUsername = computed(() => authStore.identity?.username ?? "");
const signerFullName = computed(() => {
  const identity = authStore.identity;
  if (!identity) return "";
  return [identity.firstName, identity.lastName]
    .filter(Boolean)
    .join(" ")
    .trim();
});

const proposalAttestation = computed(() =>
  buildWorkspaceAttestation({
    authStore,
    username: signerUsername.value,
    signerName: signerFullName.value,
    recordTitle:
      props.proposal.plan?.title ||
      props.proposal.intent ||
      "Governed AI Clinical Proposal",
    recordType: "AI Proposal",
    recordVersion: formatShortRevisionLabel(
      undefined,
      props.proposal.content_hash,
      "Pending Approval"
    ),
    recordScope: props.riskClass ? `Risk Class ${props.riskClass}` : undefined,
    reasons: APPROVAL_MEANINGS,
  })
);

function onSigned() {
  signing.value = false;
  emit("signed");
}

watch(() => props.proposal.ref, reset);
</script>

<style scoped>
.decision-approve {
  display: grid;
  gap: 6px;
  max-width: 560px;
}

.decision-approve h4 {
  margin: 0;
  font-size: 0.95rem;
}

.confirm {
  display: flex;
  gap: 8px;
  align-items: flex-start;
}

.decision-approve [aria-disabled="true"] {
  opacity: 0.6;
  cursor: not-allowed;
}

.blockers {
  margin: 6px 0 0;
  padding-left: 1.2rem;
  font-size: 0.85rem;
}

.note {
  color: var(--neutral-dark);
  font-size: 0.85rem;
}
</style>
