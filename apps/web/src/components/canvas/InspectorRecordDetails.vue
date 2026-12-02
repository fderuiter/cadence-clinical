<template>
  <div
    v-if="soaContext"
    id="inspector-soa-context"
    class="soa-inspector-details"
  >
    <dl class="details">
      <dt>Status</dt>
      <dd id="inspector-soa-status">{{ soaContext.statusLabel }}</dd>

      <template v-if="soaContext.epochName">
        <dt>Epoch</dt>
        <dd id="inspector-soa-epoch">{{ soaContext.epochName }}</dd>
      </template>

      <template v-if="soaContext.column">
        <dt>Planned visit</dt>
        <dd id="inspector-soa-visit">
          {{ soaContext.column.name }}
          <code class="inspector-mono"
            >({{ soaContext.column.activity_id }})</code
          >
        </dd>
        <template v-if="soaContext.visitWindowLabel">
          <dt>Visit window</dt>
          <dd id="inspector-soa-window" class="numeric">
            {{ soaContext.visitWindowLabel }}
          </dd>
        </template>
        <dt>Locations</dt>
        <dd id="inspector-soa-locations">
          {{
            soaContext.locations.length
              ? soaContext.locations.join(", ")
              : "Unspecified"
          }}
        </dd>
        <template
          v-if="soaContext.kind === 'cell' && soaContext.visitElementRef"
        >
          <dt>Visit element</dt>
          <dd id="inspector-soa-visit-element">
            <NodeRefChip
              :node-ref="soaContext.visitElementRef"
              :to="cellElementSelectionLocation(soaContext.visitElementRef)"
            />
          </dd>
        </template>
      </template>

      <template v-if="soaContext.row">
        <dt>Collection form</dt>
        <dd id="inspector-soa-form">
          {{ soaContext.row.name }}
          <code class="inspector-mono"
            >({{ soaContext.row.collection_spec_id }})</code
          >
        </dd>
        <dt>Form metadata</dt>
        <dd id="inspector-soa-form-meta" class="numeric">
          {{ soaContext.itemCount }}
          {{ soaContext.itemCount === 1 ? "item" : "items"
          }}<template v-if="soaContext.frequencyLabel">
            · {{ soaContext.frequencyLabel }}</template
          >{{ soaContext.repeating ? " · Repeating" : "" }}
        </dd>
        <template v-if="soaContext.concepts.length > 0">
          <dt>Concepts</dt>
          <dd id="inspector-soa-concepts" class="inspector-chip-list">
            <NodeRefChip
              v-for="conceptRef in soaContext.concepts"
              :key="conceptRef"
              :node-ref="conceptRef"
              :to="conceptSelectionLocation(conceptRef)"
            />
          </dd>
        </template>
        <template
          v-if="soaContext.kind === 'cell' && soaContext.formElementRef"
        >
          <dt>Form element</dt>
          <dd id="inspector-soa-form-element">
            <NodeRefChip
              :node-ref="soaContext.formElementRef"
              :to="cellElementSelectionLocation(soaContext.formElementRef)"
            />
          </dd>
        </template>
      </template>

      <dt>Governance</dt>
      <dd id="inspector-soa-governance">
        {{ soaContext.governanceStatusLabel }}
      </dd>

      <template v-if="soaContext.protocolElementRef">
        <dt>Protocol element</dt>
        <dd>
          <NodeRefChip :node-ref="soaContext.protocolElementRef" />
        </dd>
      </template>

      <template v-if="soaContext.formSnapshotRef">
        <dt>Form snapshot</dt>
        <dd>
          <NodeRefChip :node-ref="soaContext.formSnapshotRef" />
        </dd>
      </template>

      <template v-if="soaContext.isUngoverned">
        <dt>Draft details</dt>
        <dd id="inspector-soa-draft-summary">
          <p class="inspector-draft-line">
            {{ draftSummaryHeadline }}
          </p>
          <p
            v-if="soaContext.draftSummary?.amendment"
            class="inspector-draft-meta"
          >
            {{ soaContext.draftSummary.amendment.classification }} ·
            {{ soaContext.draftSummary.amendment.transition_policy }}
          </p>
          <p
            v-if="soaContext.draftFormSummary?.items?.length"
            class="inspector-draft-meta numeric"
          >
            Draft form fields ({{ soaContext.draftFormSummary.items.length }}):
            {{
              soaContext.draftFormSummary.items
                .map((item) => item.prompt || item.concept)
                .join(", ")
            }}
          </p>
          <p
            v-if="soaContext.draftSummary?.import_notes?.length"
            class="inspector-draft-meta numeric"
          >
            {{ soaContext.draftSummary.import_notes.length }} import
            {{
              soaContext.draftSummary.import_notes.length === 1
                ? "note"
                : "notes"
            }}
            recorded
          </p>
        </dd>
      </template>
    </dl>

    <section
      v-if="soaContext.footnotes.length > 0"
      id="inspector-soa-footnotes"
      class="inspector-soa-footnotes"
      aria-label="Applicable schedule footnotes"
    >
      <h3 class="inspector-subheading">Footnotes</h3>
      <ol class="inspector-footnote-list">
        <li
          v-for="fn in soaContext.footnotes"
          :key="fn.number"
          class="inspector-footnote-item"
        >
          <span class="inspector-footnote-num numeric">[{{ fn.number }}]</span>
          <span v-if="fn.kind" class="inspector-footnote-kind"
            >{{ fn.kind }}:</span
          >
          <span>{{ fn.text }}</span>
        </li>
      </ol>
    </section>

    <router-link
      v-if="hasRouter && soaContext.newFormLocation"
      id="inspector-open-cell-form"
      data-testid="inspector-soa-conduct-link"
      class="inspector-link"
      :to="soaContext.newFormLocation"
    >
      {{
        soaContext.participantLabel
          ? `Start form in Conduct for ${soaContext.participantLabel}`
          : "Start form in Conduct"
      }}
    </router-link>
  </div>

  <div v-else-if="protocolVersion" class="inspector-version-wrap">
    <dl id="inspector-version" class="details">
      <dt>Status</dt>
      <dd id="inspector-version-status">
        {{ protocolVersion.status }}
      </dd>
      <dt>Amends</dt>
      <dd>
        <NodeRefChip
          v-if="protocolVersion.parent_version"
          :node-ref="protocolVersion.parent_version"
        />
        <template v-else>Nothing: this is the study's first version</template>
      </dd>
      <dt>Amendment intent</dt>
      <dd>{{ protocolVersion.amendment_intent || "None recorded" }}</dd>
      <template v-if="protocolVersion.approval_attestation">
        <dt>Approved by</dt>
        <dd>
          <NodeRefChip :node-ref="protocolVersion.approval_attestation" />
        </dd>
      </template>
      <template v-if="protocolVersion.withdrawal_reason">
        <dt>Withdrawn because</dt>
        <dd>{{ protocolVersion.withdrawal_reason }}</dd>
      </template>
      <dt>Verification</dt>
      <dd>
        <details
          v-if="protocolVersion.content_hash"
          class="inspector-ref-details"
        >
          <summary class="inspector-ref-summary">Content digest</summary>
          <code class="inspector-ref-code">{{
            protocolVersion.content_hash
          }}</code>
        </details>
        <template v-else>Not sealed yet</template>
      </dd>
      <template v-if="designSummary">
        <dt>Design forms</dt>
        <dd id="inspector-version-forms" class="numeric">
          {{ designSummary.form_count }}
          {{ designSummary.form_count === 1 ? "form" : "forms" }} ({{
            designSummary.item_count
          }}
          {{ designSummary.item_count === 1 ? "item" : "items" }})
        </dd>
        <template
          v-if="
            designSummary.import_notes && designSummary.import_notes.length > 0
          "
        >
          <dt>Import notes</dt>
          <dd id="inspector-version-notes" class="numeric">
            {{ designSummary.import_notes.length }} recorded
          </dd>
        </template>
      </template>
    </dl>

    <router-link
      v-if="switchWorkspaceVersionLocation"
      id="inspector-switch-version"
      data-testid="inspector-switch-version"
      class="inspector-link"
      :to="switchWorkspaceVersionLocation"
    >
      Switch workspace to Version {{ protocolVersion.number }}
    </router-link>

    <router-link
      v-if="versionSoaLocation"
      id="inspector-open-soa"
      class="inspector-link"
      :to="versionSoaLocation"
    >
      Open Schedule of activities
    </router-link>
  </div>

  <template v-else-if="genericDisplay">
    <p
      v-if="genericNodeLoading"
      id="inspector-generic-loading"
      class="inspector-empty"
      role="status"
    >
      Loading record details…
    </p>
    <p
      v-else-if="genericDisplay.masked"
      id="inspector-generic-masked"
      class="inspector-empty"
    >
      Details for this {{ genericDisplay.kindLabel.toLowerCase() }} are hidden
      ({{ genericDisplay.maskReason }}).
    </p>
    <dl v-else id="inspector-generic" class="details">
      <dt>Record type</dt>
      <dd id="inspector-generic-kind">{{ genericDisplay.kindLabel }}</dd>
      <template v-if="genericDisplay.code">
        <dt>Code</dt>
        <dd id="inspector-generic-code" class="inspector-mono">
          {{ genericDisplay.code }}
        </dd>
      </template>
      <template
        v-if="
          genericDisplay.title && genericDisplay.title !== genericDisplay.code
        "
      >
        <dt>Title</dt>
        <dd id="inspector-generic-title">{{ genericDisplay.title }}</dd>
      </template>
      <template v-if="genericDisplay.status">
        <dt>Status</dt>
        <dd id="inspector-generic-status">{{ genericDisplay.status }}</dd>
      </template>
      <dt>Study</dt>
      <dd class="inspector-mono">{{ studyCode }}</dd>
    </dl>
  </template>
</template>

<script setup lang="ts">
import { computed, getCurrentInstance, ref, watch } from "vue";
import type { RouteLocationRaw } from "vue-router";
import {
  kernelApi,
  type KernelProtocolDraftSummary,
  type KernelProtocolVersion,
} from "../../api/kernelApi";
import type { getNodeDisplay } from "../../canvas/nodeResolver";
import { useScopedNavigation } from "../../composables/useScopedNavigation";
import NodeRefChip from "./NodeRefChip.vue";
import {
  protocolVersionRefsMatch,
  type SoaInspectorContext,
} from "./soaInspectorContext";

const props = defineProps<{
  studyCode: string;
  soaContext?: SoaInspectorContext | null;
  protocolVersion?: KernelProtocolVersion | null;
  workspaceVersionRef?: string;
  genericDisplay?: ReturnType<typeof getNodeDisplay> | null;
  genericNodeLoading?: boolean;
}>();

const instance = getCurrentInstance();
const hasRouter = Boolean(instance?.appContext.config.globalProperties.$router);
const { route, scopedStudyLocation } = useScopedNavigation(
  () => props.studyCode
);

const isOnSoaSection = computed(
  () => route.value?.query?.section === "schedule-of-activities"
);

const versionSoaLocation = computed<RouteLocationRaw | null>(() => {
  if (!hasRouter || !props.protocolVersion?.ref || isOnSoaSection.value) {
    return null;
  }
  return scopedStudyLocation({
    stage: "design",
    section: "schedule-of-activities",
    version: props.protocolVersion.ref,
    node: props.protocolVersion.ref,
  });
});

const switchWorkspaceVersionLocation = computed<RouteLocationRaw | null>(() => {
  if (!hasRouter || !props.protocolVersion?.ref) return null;
  const routeVersion =
    typeof route.value?.query?.version === "string"
      ? route.value.query.version.trim()
      : "";
  const activeVersion =
    (props.workspaceVersionRef ?? "").trim() || routeVersion;
  if (
    !activeVersion ||
    protocolVersionRefsMatch(activeVersion, props.protocolVersion.ref)
  ) {
    return null;
  }
  return scopedStudyLocation({
    stage: "design",
    section: isOnSoaSection.value
      ? "schedule-of-activities"
      : "protocol-versions",
    version: props.protocolVersion.ref,
    node: props.protocolVersion.ref,
    visit: undefined,
    spec: undefined,
  });
});

function cellElementSelectionLocation(
  elementRef: string
): RouteLocationRaw | null {
  if (!hasRouter || !props.soaContext) return null;
  return scopedStudyLocation({
    stage: "design",
    section: "schedule-of-activities",
    version: props.soaContext.versionRef || undefined,
    node: elementRef,
    visit: props.soaContext.column?.activity_id || undefined,
    spec: props.soaContext.row?.collection_spec_id || undefined,
  });
}

function conceptSelectionLocation(conceptRef: string): RouteLocationRaw | null {
  if (!hasRouter || !props.soaContext) return null;
  return scopedStudyLocation({
    stage: "design",
    section: "schedule-of-activities",
    version: props.soaContext.versionRef || undefined,
    node: conceptRef,
    visit: props.soaContext.column?.activity_id || undefined,
    spec: props.soaContext.row?.collection_spec_id || undefined,
  });
}

const draftSummaryHeadline = computed(() => {
  const ctx = props.soaContext;
  if (!ctx) return "";
  if (ctx.draftSummary?.amendment?.summary_of_changes) {
    return ctx.draftSummary.amendment.summary_of_changes;
  }
  if (ctx.version?.amendment_intent) {
    return ctx.version.amendment_intent;
  }
  if (ctx.draftSummary?.title) {
    return `${ctx.draftSummary.title} (${ctx.draftSummary.form_count} forms, ${ctx.draftSummary.item_count} items)`;
  }
  if (ctx.protocolElementRef) {
    return "Ungoverned draft schedule — draft protocol element lineage is active; form snapshot IDs seal upon approval.";
  }
  return "Ungoverned draft schedule — protocol element and form snapshot IDs seal upon approval.";
});

const designSummary = ref<KernelProtocolDraftSummary | null>(null);
let designSummaryReq = 0;

watch(
  () => props.protocolVersion?.ref,
  async (versionRef) => {
    const req = ++designSummaryReq;
    designSummary.value = null;
    if (
      !versionRef ||
      typeof kernelApi.getProtocolDesignSummary !== "function"
    ) {
      return;
    }
    try {
      const summary = await kernelApi.getProtocolDesignSummary(versionRef);
      if (req === designSummaryReq) designSummary.value = summary;
    } catch {
      // Optional summary when protocol content exists.
    }
  },
  { immediate: true }
);
</script>

<style scoped>
.soa-inspector-details,
.inspector-version-wrap {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.inspector-mono {
  font-family: var(--semantic-font-mono);
  font-size: 0.78rem;
}

.numeric,
#inspector-version-forms,
#inspector-version-notes {
  font-variant-numeric: tabular-nums;
}

.inspector-chip-list {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.inspector-draft-line {
  margin: 0;
}

.inspector-draft-meta {
  margin: 4px 0 0;
  font-size: 0.78rem;
  color: var(--neutral-dark);
}

.inspector-soa-footnotes {
  border-top: 1px solid var(--border);
  padding-top: 8px;
}

.inspector-subheading {
  margin: 0 0 6px;
  font-size: 0.78rem;
  font-weight: 600;
  color: var(--neutral-dark);
}

.inspector-footnote-list {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 0.82rem;
}

.inspector-footnote-item {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.inspector-footnote-num {
  font-weight: 600;
  color: var(--neutral-dark);
}

.inspector-footnote-kind {
  font-weight: 500;
  text-transform: capitalize;
  color: var(--neutral-dark);
}

.inspector-link {
  display: inline-flex;
  align-items: center;
  min-height: 24px;
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--accent, var(--semantic-color-interactive-primary));
  text-decoration: underline;
  text-underline-offset: 2px;
}

.inspector-empty {
  margin: 0;
  color: var(--neutral-dark);
}

.inspector-ref-code {
  font-family: var(--semantic-font-mono);
  font-size: 0.75rem;
  color: var(--neutral-dark);
  overflow-wrap: anywhere;
}
</style>
