<template>
  <section
    id="schedule-of-activities-section"
    class="soa-section"
    aria-labelledby="schedule-of-activities-title"
    :aria-busy="loading || soaLoading"
  >
    <div class="soa-header">
      <div class="soa-header-copy">
        <h2 id="schedule-of-activities-title" tabindex="-1">
          Schedule of activities
        </h2>
        <div
          v-if="error || soaError"
          id="soa-status"
          class="soa-status"
          role="alert"
        >
          <p class="soa-status-text">
            Schedule of activities couldn't be loaded right now.
          </p>
          <SupportDetails :detail="error || soaError" />
        </div>
        <p v-else id="soa-status" class="soa-status" role="status">
          {{ statusLine }}
        </p>
      </div>

      <div v-if="visibleVersions.length" class="soa-toolbar">
        <label for="soa-version-select" class="soa-toolbar-label">
          Protocol version
        </label>
        <select
          id="soa-version-select"
          class="soa-version-select"
          :value="activeVersionRef"
          :disabled="soaLoading"
          @change="onVersionChange"
        >
          <option
            v-for="ver in visibleVersions"
            :key="ver.ref!"
            :value="ver.ref!"
          >
            Version {{ ver.number }} ({{ ver.status }})
          </option>
        </select>

        <span v-if="activeVersion" class="soa-status-pill">
          {{ activeVersion.status }}
        </span>

        <div
          v-if="parentVersionNodeRef && parentVersionLabel"
          class="soa-parent-group"
        >
          <span class="soa-meta-label">Amends:</span>
          <NodeRefChip
            id="soa-amends-chip"
            :node-ref="parentVersionNodeRef"
            :fallback-title="parentVersionLabel"
            :to="chipLocationFor(parentVersionNodeRef)"
            @select="inspectParentVersion"
          />
          <button
            type="button"
            class="soa-parent-chip"
            data-testid="soa-parent-peek-btn"
            :aria-label="`Amends ${parentDisplayText}. Peek parent protocol version`"
            @click="openParentVersionPeek"
          >
            <span class="sr-only">Amends: {{ parentDisplayText }} </span>
            <Eye :size="13" aria-hidden="true" />
            <span class="soa-parent-peek-btn">{{ parentPeekLabel }}</span>
          </button>
        </div>
      </div>
    </div>

    <div
      v-if="soa && (soa.content_hash || soa.hash)"
      id="soa-hashes"
      class="soa-hash-bar"
    >
      <span v-if="soa.content_hash" class="soa-hash-item">
        Content digest: <code>{{ soa.content_hash }}</code>
      </span>
      <span v-if="soa.hash" class="soa-hash-item">
        Matrix digest: <code>{{ soa.hash }}</code>
      </span>
    </div>

    <template v-if="soa && !soaError">
      <p
        v-if="!soa.columns.length && !soa.rows.length"
        id="soa-empty"
        class="soa-empty"
        role="status"
      >
        No planned visits or collection specifications are recorded for this
        protocol version yet.
      </p>

      <template v-else>
        <div
          id="soa-matrix-wrapper"
          ref="matrixContainerRef"
          class="soa-matrix-wrapper scrollable-table-wrapper"
        >
          <table id="soa-matrix-table" class="soa-table">
            <caption class="sr-only">
              Schedule of activities for
              {{
                studyCode
              }}
              {{
                activeVersion ? `Version ${activeVersion.number}` : ""
              }}
            </caption>
            <thead>
              <tr class="soa-epoch-row">
                <th
                  scope="col"
                  rowspan="2"
                  class="soa-sticky-col soa-corner-th"
                >
                  Collection specification &amp; concepts
                </th>
                <th
                  v-for="epoch in epochSpans"
                  :key="epoch.key"
                  :colspan="epoch.span"
                  scope="colgroup"
                  class="soa-epoch-th"
                >
                  <div class="soa-epoch-inner">
                    <span>{{ epoch.name }}</span>
                    <NodeRefChip
                      v-if="epoch.protocolElement"
                      :node-ref="epoch.protocolElement"
                      :fallback-title="epoch.name"
                      :to="chipLocationFor(epoch.protocolElement)"
                    />
                  </div>
                </th>
              </tr>
              <tr class="soa-visit-row">
                <th
                  v-for="col in soa.columns"
                  :key="col.activity_id"
                  scope="col"
                  class="soa-visit-th"
                  :class="{
                    'soa-visit-th--selected':
                      selectedVisitId === col.activity_id,
                  }"
                >
                  <button
                    :id="`soa-col-${col.activity_id}`"
                    type="button"
                    class="soa-visit-btn"
                    :aria-pressed="
                      selectedVisitId === col.activity_id && !selectedSpecId
                    "
                    @click="onColumnClick(col)"
                  >
                    <span class="soa-visit-name">
                      {{ col.name }}
                      <sup
                        v-if="col.footnotes?.length"
                        class="soa-footnote-ref numeric"
                      >
                        [{{ col.footnotes.join(",") }}]
                      </sup>
                    </span>
                    <span class="soa-visit-window numeric">
                      <CalendarClock :size="12" aria-hidden="true" />
                      {{ formatVisitTiming(col) }}
                    </span>
                    <span
                      v-if="col.locations?.length"
                      class="soa-visit-locations"
                    >
                      <MapPin :size="12" aria-hidden="true" />
                      {{ col.locations.join(", ") }}
                    </span>
                    <span v-if="col.repeating" class="soa-badge-repeating">
                      <Repeat :size="11" aria-hidden="true" />
                      Repeating
                    </span>
                  </button>
                </th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(row, rowIdx) in soa.rows"
                :id="`soa-row-${row.collection_spec_id}`"
                :key="row.collection_spec_id"
                class="soa-row"
                :class="{
                  'soa-row--selected':
                    selectedSpecId === row.collection_spec_id,
                }"
              >
                <th scope="row" class="soa-sticky-col soa-row-th">
                  <div class="soa-row-header">
                    <button
                      :id="`soa-row-btn-${row.collection_spec_id}`"
                      type="button"
                      class="soa-row-btn"
                      :aria-pressed="
                        selectedSpecId === row.collection_spec_id &&
                        !selectedVisitId
                      "
                      @click="onRowClick(row)"
                    >
                      <span class="soa-row-title">
                        {{ row.name }}
                        <sup
                          v-if="row.footnotes?.length"
                          class="soa-footnote-ref numeric"
                        >
                          [{{ row.footnotes.join(",") }}]
                        </sup>
                      </span>
                      <span class="soa-row-meta">
                        <code class="soa-code">{{
                          row.collection_spec_id
                        }}</code>
                        <span class="numeric">
                          {{ formatRowFrequency(row) }}
                        </span>
                        <span v-if="row.repeating" class="soa-badge-repeating">
                          <Repeat :size="11" aria-hidden="true" />
                          Repeating
                        </span>
                      </span>
                    </button>

                    <div class="soa-row-chips">
                      <NodeRefChip
                        v-if="rowElementRef(row.protocol_element)"
                        :node-ref="rowElementRef(row.protocol_element)!"
                        :fallback-title="row.name"
                        :to="
                          chipLocationFor(
                            rowElementRef(row.protocol_element)!,
                            row.collection_spec_id
                          )
                        "
                      />
                      <NodeRefChip
                        v-if="rowElementRef(row.form_version_snapshot)"
                        :node-ref="rowElementRef(row.form_version_snapshot)!"
                        :fallback-title="`${row.name} form`"
                        :to="
                          chipLocationFor(
                            rowElementRef(row.form_version_snapshot)!,
                            row.collection_spec_id
                          )
                        "
                      />
                      <template
                        v-for="concept in row.concepts"
                        :key="`${row.collection_spec_id}-${concept}`"
                      >
                        <NodeRefChip
                          v-if="normalizeLookupNodeRef(concept)"
                          :node-ref="normalizeLookupNodeRef(concept)!"
                          :to="
                            chipLocationFor(
                              normalizeLookupNodeRef(concept)!,
                              row.collection_spec_id
                            )
                          "
                        />
                        <code v-else class="soa-concept-code">{{
                          concept
                        }}</code>
                      </template>
                    </div>
                  </div>
                </th>

                <SoaMatrixCell
                  v-for="(col, colIdx) in soa.columns"
                  :key="`${row.collection_spec_id}-${col.activity_id}`"
                  :row="row"
                  :col="col"
                  :row-idx="rowIdx"
                  :col-idx="colIdx"
                  :scheduled="isScheduled(row, colIdx)"
                  :selected="
                    selectedVisitId === col.activity_id &&
                    selectedSpecId === row.collection_spec_id
                  "
                  :tabindex="getCellTabindex(rowIdx, colIdx)"
                  :cell-label="
                    cellAriaLabel(row, col, isScheduled(row, colIdx))
                  "
                  :active-version="activeVersion"
                  :footnotes="footnotesForCell(row, col)"
                  :participant-label="participantLabel"
                  :new-form-location="
                    isScheduled(row, colIdx) && newFormCellLocationFor
                      ? newFormCellLocationFor(
                          row.collection_spec_id,
                          col.activity_id
                        )
                      : null
                  "
                  @cell-focus="onMatrixCellFocus"
                  @cell-keydown="handleCellKeyDown"
                  @cell-click="onCellClick"
                />
              </tr>
            </tbody>
          </table>
        </div>

        <ScheduleOfActivitiesMobileCards
          :soa="soa"
          :selected-visit-id="selectedVisitId"
          :selected-spec-id="selectedSpecId"
          :participant-label="participantLabel"
          :new-form-cell-location-for="newFormCellLocationFor"
          @column-click="onColumnClick"
          @row-click="onRowClick"
          @row-focus="
            (r) =>
              emit('focusCell', { visitId: null, specId: r.collection_spec_id })
          "
          @cell-click="onCellClick"
          @cell-focus="
            (r, c) =>
              emit('focusCell', {
                visitId: c.activity_id,
                specId: r.collection_spec_id,
              })
          "
        />
      </template>

      <footer
        v-if="soa.footnotes?.length"
        id="soa-footnotes"
        class="soa-footnotes"
        aria-labelledby="soa-footnotes-heading"
      >
        <h3 id="soa-footnotes-heading" class="soa-footnotes-title">
          Protocol footnotes
        </h3>
        <ol id="soa-footnotes-list" class="soa-footnotes-list">
          <li
            v-for="fn in soa.footnotes"
            :key="fn.number"
            class="soa-footnote-item"
          >
            <span class="soa-footnote-num numeric">[{{ fn.number }}]</span>
            <span v-if="fn.kind" class="soa-footnote-kind">{{ fn.kind }}</span>
            <span>{{ fn.text }}</span>
          </li>
        </ol>
      </footer>
    </template>
  </section>
</template>

<script setup lang="ts">
import { getCurrentInstance, ref } from "vue";
import type { RouteLocationRaw } from "vue-router";
import { CalendarClock, Eye, MapPin, Repeat } from "lucide-vue-next";
import { use2DGrid } from "ui";
import type { KernelSoaColumn, KernelSoaRow } from "../../api/kernelApi";
import { normalizeLookupNodeRef } from "../../canvas/nodeResolver";
import { useScopedNavigation } from "../../composables/useScopedNavigation";
import NodeRefChip from "./NodeRefChip.vue";
import ScheduleOfActivitiesMobileCards from "./ScheduleOfActivitiesMobileCards.vue";
import SoaMatrixCell from "./SoaMatrixCell.vue";
import SupportDetails from "./SupportDetails.vue";
import type {
  SoaContextSnapshot,
  SoaSelectionPayload,
} from "./soaInspectorContext";
import { useScheduleOfActivities } from "./useScheduleOfActivities";

const props = withDefaults(
  defineProps<{
    studyCode: string;
    versionRef?: string;
    selectedRef?: string;
    selectedVisitId?: string;
    selectedSpecId?: string;
    participantLabel?: string | null;
    newFormCellLocationFor?:
      | ((specId: string, visitId?: string | null) => RouteLocationRaw | null)
      | null;
  }>(),
  {
    versionRef: "",
    selectedRef: "",
    selectedVisitId: "",
    selectedSpecId: "",
    participantLabel: null,
    newFormCellLocationFor: null,
  }
);

const emit = defineEmits<{
  selectNode: [nodeRef: string];
  select: [payload: SoaSelectionPayload];
  focusCell: [payload: { visitId: string | null; specId: string | null }];
  contextChange: [snapshot: SoaContextSnapshot];
}>();

const instance = getCurrentInstance();
const hasRouter = Boolean(instance?.appContext.config.globalProperties.$router);
const { scopedStudyLocation } = useScopedNavigation(() => props.studyCode);

const {
  loading,
  error,
  soaLoading,
  soaError,
  soa,
  visibleVersions,
  activeVersionRef,
  activeVersion,
  parentVersionNodeRef,
  parentVersionLabel,
  parentDisplayText,
  parentPeekLabel,
  epochSpans,
  statusLine,
  helpers,
} = useScheduleOfActivities(props, {
  onSelect: (payload) => {
    emit("select", payload);
    emit("selectNode", payload.nodeRef);
  },
  onContextChange: (snapshot) => emit("contextChange", snapshot),
});

const {
  isScheduled,
  rowElementRef,
  formatVisitTiming,
  formatRowFrequency,
  footnotesForCell,
  cellAriaLabel,
  onVersionChange,
  onColumnClick,
  onRowClick,
  onCellClick,
  inspectParentVersion,
  openParentVersionPeek,
} = helpers;

const matrixContainerRef = ref<HTMLElement | null>(null);
const { getCellTabindex, selectCell, handleCellKeyDown } = use2DGrid(
  () => soa.value?.rows.length ?? 0,
  () => soa.value?.columns.length ?? 0,
  { containerRef: matrixContainerRef }
);

function chipLocationFor(
  nodeRef: string,
  specId?: string
): RouteLocationRaw | null {
  if (!hasRouter || !nodeRef) return null;
  return scopedStudyLocation({
    stage: "design",
    section: "schedule-of-activities",
    version: activeVersionRef.value || undefined,
    node: nodeRef,
    spec: specId || undefined,
  });
}

function onMatrixCellFocus(
  rowIdx: number,
  colIdx: number,
  row: KernelSoaRow,
  col: KernelSoaColumn
) {
  selectCell(rowIdx, colIdx, false);
  emit("focusCell", {
    visitId: col.activity_id,
    specId: row.collection_spec_id,
  });
}
</script>

<style scoped src="./scheduleOfActivitiesSection.css"></style>
