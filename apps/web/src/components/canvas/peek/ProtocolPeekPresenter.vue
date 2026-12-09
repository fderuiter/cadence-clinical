<template>
  <div class="peek-presenter" data-testid="protocol-peek-presenter">
    <section class="peek-section" aria-labelledby="peek-protocol-context">
      <h3 id="peek-protocol-context" class="peek-section__heading">Context</h3>
      <dl class="peek-dl peek-tabular">
        <div v-if="data.studyCode" class="peek-dl__row">
          <dt>Study</dt>
          <dd class="peek-dl__value">{{ data.studyCode }}</dd>
        </div>
        <div class="peek-dl__row">
          <dt>Version</dt>
          <dd class="peek-dl__value">{{ data.versionLabel }}</dd>
        </div>
        <div class="peek-dl__row">
          <dt>Status</dt>
          <dd class="peek-dl__value">{{ data.statusLabel }}</dd>
        </div>
        <div v-if="data.parentVersionRef" class="peek-dl__row">
          <dt>Parent version</dt>
          <dd class="peek-dl__value">
            <button
              type="button"
              class="peek-inline-link"
              data-testid="protocol-peek-parent-link"
              @click="onInspectParent"
            >
              {{ data.parentVersionLabel }}
            </button>
          </dd>
        </div>
      </dl>
    </section>

    <section
      v-if="data.formCount !== null || data.amendmentIntent"
      class="peek-section"
      aria-labelledby="peek-protocol-design"
    >
      <h3 id="peek-protocol-design" class="peek-section__heading">
        Protocol design
      </h3>
      <dl v-if="data.formCount !== null" class="peek-dl peek-tabular">
        <div class="peek-dl__row">
          <dt>Case report forms</dt>
          <dd class="peek-dl__value">{{ data.formCount }}</dd>
        </div>
        <div v-if="data.itemCount !== null" class="peek-dl__row">
          <dt>Collection items</dt>
          <dd class="peek-dl__value">{{ data.itemCount }}</dd>
        </div>
      </dl>
      <p v-if="data.amendmentIntent" class="peek-body-copy">
        {{ data.amendmentIntent }}
      </p>
    </section>

    <section
      v-if="data.withdrawalReason"
      class="peek-section"
      aria-labelledby="peek-protocol-withdrawal"
    >
      <h3 id="peek-protocol-withdrawal" class="peek-section__heading">
        Withdrawal reason
      </h3>
      <p class="peek-body-copy">{{ data.withdrawalReason }}</p>
    </section>
  </div>
</template>

<script setup lang="ts">
import type { ProtocolPeekData } from "../../../composables/useEntityPeekQuery";
import "./peekPresenter.css";

const props = defineProps<{
  data: ProtocolPeekData;
}>();

const emit = defineEmits<{
  inspectEntity: [
    payload: { nodeRef: string; label?: string; studyCode?: string },
  ];
}>();

function onInspectParent() {
  if (!props.data.parentVersionRef) return;
  emit("inspectEntity", {
    nodeRef: props.data.parentVersionRef,
    label: props.data.parentVersionLabel,
    studyCode: props.data.studyCode || undefined,
  });
}
</script>
