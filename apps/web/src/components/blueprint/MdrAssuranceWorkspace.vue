<template>
  <div class="card" style="margin-bottom: 20px">
    <div class="mdr-authoring-header">
      <div>
        <span class="card-title" style="font-size: 1.1rem; font-weight: 700"
          >Schedule of Activities (SoA) Matrix &amp; Protocol Timeline</span
        >
        <p class="mdr-revision-meta tabular-nums">
          {{ studyTitle }} · Applied revision {{ appliedRevision }}
          <span v-if="hasPendingEdits"> · Unsaved edits</span>
        </p>
      </div>
      <div class="mdr-toolbar-actions">
        <button
          id="btn-discard-pending"
          type="button"
          class="btn btn-secondary btn-sm"
          :disabled="!hasPendingEdits || isApplyingDefinition"
          @click="emit('discard')"
        >
          Discard pending edits
        </button>
        <button
          id="btn-update-soa"
          type="button"
          class="btn btn-primary btn-sm"
          :disabled="isApplyingDefinition"
          @click="emit('apply')"
        >
          {{ isApplyingDefinition ? "Validating..." : "Apply definition" }}
        </button>
        <button
          id="btn-open-usdm-modal"
          type="button"
          class="btn btn-secondary btn-sm mdr-icon-btn"
          @click="emit('open-usdm-modal')"
        >
          <ClinicalIcon name="alert-triangle" :size="16" /> Ingest &amp;
          Synthesize USDM Protocol
        </button>
        <button
          id="btn-export-usdm"
          type="button"
          class="btn btn-secondary btn-sm mdr-icon-btn"
          @click="emit('export-usdm')"
        >
          <ClinicalIcon name="download" :size="16" /> Export JSON
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm"
          @click="emit('update:showUsdmJson', !showUsdmJson)"
        >
          {{
            showUsdmJson ? "Hide USDM JSON Source" : "CDISC USDM JSON Source"
          }}
        </button>
        <span v-if="soaLoading" class="mdr-pane-meta">(Syncing...)</span>
      </div>
    </div>

    <div
      class="mdr-authoring-split"
      :class="{ 'mdr-authoring-split--two-pane': showUsdmJson }"
    >
      <section class="mdr-pane" aria-label="Applied visual schedule">
        <div class="mdr-pane-header">
          <h2 class="mdr-pane-title tabular-nums">
            Applied visual schedule — Revision {{ appliedRevision }}
          </h2>
          <span class="mdr-pane-meta">/blueprint/mdr</span>
        </div>
        <div class="mdr-pane-body">
          <div
            v-if="assuranceDiagnostics.length > 0"
            class="mdr-inline-notice mdr-inline-notice--warning"
            role="status"
          >
            Applied revision preserved while pending edits contain validation
            errors.
          </div>
          <div id="soa-matrix-container">
            <ClinicalSoAMatrix :soa-data="soaData ?? undefined" />
            <div style="margin-top: 24px">
              <ClinicalGanttVisualizer />
            </div>
          </div>
        </div>
      </section>

      <section
        v-if="showUsdmJson"
        class="mdr-pane json-editor-container"
        aria-label="Pending definition text"
      >
        <div class="mdr-pane-header">
          <h2 class="mdr-pane-title">
            Pending definition text<span v-if="hasPendingEdits">
              · Unsaved edits</span
            >
          </h2>
          <div class="mdr-toolbar-actions">
            <span class="mdr-pane-meta">schema: mdr-v3.2</span>
            <button
              id="btn-reset-usdm"
              type="button"
              class="badge mdr-reset-badge"
              @click="emit('reset-usdm')"
            >
              Reset Mock JSON
            </button>
          </div>
        </div>
        <div class="mdr-pane-body">
          <div
            v-if="staleExternalRefresh"
            class="mdr-inline-notice mdr-inline-notice--warning"
            role="status"
          >
            <span>
              An external study revision arrived while you have unsaved pending
              edits. Your pending buffer was preserved.
            </span>
            <div class="mdr-toolbar-actions">
              <button
                type="button"
                class="btn btn-secondary btn-sm"
                @click="emit('keep-pending')"
              >
                Keep pending edits
              </button>
              <button
                type="button"
                class="btn btn-primary btn-sm"
                @click="emit('reload-external')"
              >
                Reload external revision
              </button>
            </div>
          </div>
          <textarea
            id="usdm-json"
            ref="textareaRef"
            :value="usdmText"
            class="json-editor mdr-json-textarea"
            :class="{
              'mdr-json-textarea--error': assuranceDiagnostics.length > 0,
            }"
            spellcheck="false"
            aria-label="CDISC USDM Study Protocol JSON"
            @input="
              emit(
                'update:usdmText',
                ($event.target as HTMLTextAreaElement).value
              )
            "
          />
          <p class="mdr-pane-meta" style="margin: 0">
            Edits stay in the pending buffer until you click
            <strong>Apply definition</strong>. Invalid definitions keep Revision
            {{ appliedRevision }} active.
          </p>
        </div>
      </section>
    </div>

    <section
      v-if="assuranceDiagnostics.length > 0"
      class="assurance-diagnostics-dock"
      aria-label="Kernel assurance diagnostics"
    >
      <div class="assurance-diagnostics-header">
        <h2 class="assurance-diagnostics-title tabular-nums">
          Kernel assurance diagnostics —
          {{ assuranceDiagnostics.length }} blocker{{
            assuranceDiagnostics.length === 1 ? "" : "s"
          }}
        </h2>
        <span
          v-if="certificationBlocked"
          class="assurance-certification-badge"
          role="status"
        >
          Certification blocked
        </span>
      </div>
      <ClinicalDataTable
        plain
        hide-header
        density="compact"
        :interactive-rows="false"
        :page-size="Math.max(diagnosticRows.length, 25)"
        title="Kernel assurance diagnostics"
        aria-label="Kernel assurance diagnostics"
        wrapper-class="assurance-diagnostics-table-wrap"
        table-class="assurance-diagnostics-table tabular-nums"
        :columns="diagnosticColumns"
        :data="diagnosticRows"
        row-key="rowKey"
      >
        <template #cell-item_id="{ row }">
          <strong>{{ row.item_id }}</strong>
        </template>
        <template #cell-action="{ row }">
          <button
            v-if="row.rule_type === 'Terminology binding'"
            type="button"
            class="assurance-action-link"
            @click="emit('retry-lookup')"
          >
            Retry lookup
          </button>
          <button
            v-else-if="row.line_number"
            type="button"
            class="assurance-action-link"
            @click="focusLine(row.line_number)"
          >
            Focus line {{ row.line_number }}
          </button>
        </template>
      </ClinicalDataTable>
    </section>
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalDataTable, ClinicalIcon } from "ui/components";
import ClinicalSoAMatrix from "../clinical/ClinicalSoAMatrix.vue";
import ClinicalGanttVisualizer from "../clinical/ClinicalGanttVisualizer.vue";
import {
  ASSURANCE_DIAGNOSTIC_COLUMNS as diagnosticColumns,
  focusTextareaLine,
} from "../../composables/mdrAssurance.js";

interface AssuranceDiagnosticItem {
  item_id: string;
  rule_type: string;
  severity?: string;
  message: string;
  line_number?: number | null;
}

const props = withDefaults(
  defineProps<{
    studyTitle?: string;
    appliedRevision: number;
    hasPendingEdits?: boolean;
    isApplyingDefinition?: boolean;
    showUsdmJson?: boolean;
    soaLoading?: boolean;
    soaData?: Record<string, unknown> | null;
    usdmText?: string;
    staleExternalRefresh?: boolean;
    assuranceDiagnostics?: AssuranceDiagnosticItem[];
    certificationBlocked?: boolean;
  }>(),
  {
    studyTitle: "Protocol Study",
    hasPendingEdits: false,
    isApplyingDefinition: false,
    showUsdmJson: true,
    soaLoading: false,
    soaData: null,
    usdmText: "",
    staleExternalRefresh: false,
    assuranceDiagnostics: () => [],
    certificationBlocked: false,
  }
);

const emit = defineEmits<{
  (e: "discard"): void;
  (e: "apply"): void;
  (e: "open-usdm-modal"): void;
  (e: "export-usdm"): void;
  (e: "reset-usdm"): void;
  (e: "keep-pending"): void;
  (e: "reload-external"): void;
  (e: "retry-lookup"): void;
  (e: "update:showUsdmJson", value: boolean): void;
  (e: "update:usdmText", value: string): void;
}>();

const textareaRef = ref<HTMLTextAreaElement | null>(null);
const diagnosticRows = computed(() =>
  props.assuranceDiagnostics.map((diag, idx) => ({
    ...diag,
    rowKey: `${diag.item_id}-${diag.rule_type}-${idx}`,
  }))
);

function focusLine(lineNumber: number) {
  focusTextareaLine(textareaRef.value, props.usdmText, lineNumber);
}
</script>

<style scoped src="../../views/mdrView.css"></style>
