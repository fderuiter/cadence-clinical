<template>
  <div class="soa-matrix-editor">
    <div class="matrix-toolbar">
      <div class="toolbar-stats">
        <span class="stat-badge"
          ><strong>{{ localActivities.length }}</strong> Procedures</span
        >
        <span class="stat-badge"
          ><strong>{{ visits.length }}</strong> Visits</span
        >
        <span class="stat-badge highlight"
          ><strong>{{ totalAssignedCells }}</strong> Scheduled Activities</span
        >
        <span
          v-if="selectedRangeCellCount > 0"
          class="stat-badge range-badge tabular-nums"
        >
          <strong>{{ selectedRangeCellCount }}</strong> Cells Selected
        </span>
        <span
          v-else-if="isPaintRangeMode"
          class="stat-badge range-badge tabular-nums"
          data-testid="paint-range-status"
        >
          {{
            pointerSurface.pendingAnchor.value
              ? `Anchor (${pointerSurface.pendingAnchor.value.rIdx + 1}, ${pointerSurface.pendingAnchor.value.cIdx + 1}) — tap end cell`
              : "Paint Range: drag or tap two cells"
          }}
        </span>
      </div>
      <div class="toolbar-actions">
        <button
          type="button"
          class="btn btn-paint-range"
          :class="isPaintRangeMode ? 'btn-primary' : 'btn-secondary'"
          :aria-pressed="isPaintRangeMode"
          data-testid="btn-paint-range"
          @click="togglePaintRangeMode"
        >
          <ClinicalIcon name="edit" :size="16" />
          <span>Paint Range</span>
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm"
          @click="
            showAddProcedure = !showAddProcedure;
            showCloneGroup = false;
          "
        >
          + Add Procedure
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm"
          @click="
            showAddVisit = !showAddVisit;
            showCloneGroup = false;
          "
        >
          + Add Visit
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm btn-clone-group"
          @click="
            showCloneGroup = !showCloneGroup;
            showAddProcedure = false;
            showAddVisit = false;
          "
        >
          Clone Procedure Group
        </button>
      </div>
    </div>

    <!-- Range Selection Bulk Actions Bar -->
    <div v-if="selectedRangeCellCount > 0" class="range-action-banner">
      <div class="range-banner-title">
        Selected Multi-Cell Range ({{ selectedRangeCellCount }} cells)
      </div>
      <div class="range-banner-buttons">
        <button
          type="button"
          class="btn btn-primary btn-sm btn-range-assign"
          @click="applyRangeState(true)"
        >
          ✓ Assign Range
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm btn-range-unassign"
          @click="applyRangeState(false)"
        >
          ✗ Unassign Range
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-sm btn-range-clear"
          @click="clearRangeSelection"
        >
          Clear Selection
        </button>
      </div>
    </div>

    <!-- Inline Add Procedure Form -->
    <div v-if="showAddProcedure" class="inline-add-box">
      <div class="inline-form-group">
        <label for="new-proc-name">Procedure Name</label>
        <input
          id="new-proc-name"
          v-model="newProcedureName"
          placeholder="e.g. Pharmacokinetic Blood Sampling"
          class="input-text"
        />
      </div>
      <div class="inline-form-group">
        <label for="new-proc-domain">CDASH Domain</label>
        <select
          id="new-proc-domain"
          v-model="newProcedureDomain"
          class="input-select"
        >
          <option value="VS">VS - Vital Signs</option>
          <option value="EG">EG - ECG</option>
          <option value="LB">LB - Laboratory</option>
          <option value="QS">QS - Questionnaire / VAS</option>
          <option value="PE">PE - Physical Exam / Body Map</option>
          <option value="AE">AE - Adverse Events</option>
          <option value="CM">CM - Concomitant Medications</option>
          <option value="DM">DM - Demographics</option>
          <option value="EX">EX - Exposure</option>
        </select>
      </div>
      <button
        type="button"
        class="btn btn-primary btn-sm"
        :disabled="!newProcedureName.trim()"
        @click="addCustomProcedure"
      >
        Save Procedure
      </button>
      <button
        type="button"
        class="btn btn-secondary btn-sm"
        @click="showAddProcedure = false"
      >
        Cancel
      </button>
    </div>

    <!-- Inline Add Visit Form -->
    <div v-if="showAddVisit" class="inline-add-box">
      <div class="inline-form-group">
        <label for="new-visit-name">Visit Name</label>
        <input
          id="new-visit-name"
          v-model="newVisitName"
          placeholder="e.g. Visit 4 / Week 8"
          class="input-text"
        />
      </div>
      <div class="inline-form-group">
        <label for="new-visit-day">Target Day</label>
        <input
          id="new-visit-day"
          v-model.number="newVisitDay"
          type="number"
          class="input-text"
          style="width: 90px"
        />
      </div>
      <button
        type="button"
        class="btn btn-primary btn-sm"
        :disabled="!newVisitName.trim()"
        @click="addCustomVisit"
      >
        Save Visit
      </button>
      <button
        type="button"
        class="btn btn-secondary btn-sm"
        @click="showAddVisit = false"
      >
        Cancel
      </button>
    </div>

    <!-- Inline Clone Procedure Group Form -->
    <div v-if="showCloneGroup" class="inline-add-box clone-group-box">
      <div class="inline-form-group">
        <label for="clone-domain-select">Source Procedure Group (Domain)</label>
        <select
          id="clone-domain-select"
          v-model="cloneSourceDomain"
          class="input-select"
        >
          <option v-for="d in availableDomains" :key="d" :value="d">
            {{ d }} Domain
          </option>
        </select>
      </div>
      <div class="inline-form-group">
        <label for="clone-suffix-input"
          >Cloned Group Name Prefix / Suffix</label
        >
        <input
          id="clone-suffix-input"
          v-model="cloneNameSuffix"
          placeholder="e.g. (Cohort B)"
          class="input-text"
        />
      </div>
      <button
        type="button"
        class="btn btn-primary btn-sm btn-execute-clone"
        @click="executeProcedureGroupCloning"
      >
        Clone Group to Target Arm
      </button>
      <button
        type="button"
        class="btn btn-secondary btn-sm"
        @click="showCloneGroup = false"
      >
        Cancel
      </button>
    </div>

    <!-- High Density Matrix Table -->
    <!-- eslint-disable vuejs-accessibility/mouse-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
    <div ref="matrixContainerRef" class="matrix-table-container">
      <table class="soa-interactive-table">
        <thead>
          <tr>
            <th class="col-procedure-header" scope="col">
              <div class="header-with-master">
                <input
                  type="checkbox"
                  class="soa-master-checkbox master-grand-checkbox"
                  :checked="isAllMatrixAssigned"
                  :indeterminate="isMatrixPartialAssigned"
                  aria-label="Master select all matrix cells"
                  @change="toggleGrandMaster"
                  @click.stop="toggleGrandMaster"
                />
                <span>Clinical Procedure / Assessment</span>
              </div>
            </th>
            <th class="col-domain-header" scope="col">CDASH</th>
            <th
              v-for="visit in visits"
              :key="visit.visit_name"
              class="col-visit-header"
              scope="col"
            >
              <div class="visit-header-top">
                <input
                  type="checkbox"
                  class="soa-master-checkbox master-col-checkbox"
                  :checked="isColumnAllAssigned(visit.visit_name)"
                  :indeterminate="isColumnPartialAssigned(visit.visit_name)"
                  :aria-label="`Toggle all procedures for ${visit.visit_name}`"
                  @change="toggleColumnMaster(visit.visit_name)"
                  @click.stop="toggleColumnMaster(visit.visit_name)"
                />
                <div class="visit-header-title">
                  {{ visit.visit_name }}
                </div>
              </div>
              <div class="visit-header-meta">Day {{ visit.target_day }}</div>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="(act, rIdx) in localActivities"
            :key="act.activity_name"
            class="soa-row"
          >
            <td class="cell-procedure-name">
              <div class="row-procedure-flex">
                <input
                  type="checkbox"
                  class="soa-master-checkbox master-row-checkbox"
                  :checked="isRowAllAssigned(act)"
                  :indeterminate="isRowPartialAssigned(act)"
                  :aria-label="`Toggle all visits for ${act.activity_name}`"
                  @change="toggleRowMaster(act)"
                  @click.stop="toggleRowMaster(act)"
                />
                <div>
                  <span class="procedure-label">{{ act.activity_name }}</span>
                  <span
                    v-if="act.biomedical_concept_code"
                    class="concept-code-tag"
                  >
                    {{ act.biomedical_concept_code }}
                  </span>
                </div>
              </div>
            </td>
            <td class="cell-domain-tag">
              <span
                class="cdash-badge"
                :class="`cdash-${act.cdash_domain.toLowerCase()}`"
              >
                {{ act.cdash_domain }}
              </span>
            </td>
            <td
              v-for="(visit, cIdx) in visits"
              :key="visit.visit_name"
              class="cell-toggle focus-ring-inset"
              :class="{
                active: isAssigned(act, visit.visit_name),
                'in-range':
                  isCellInSelectedRange(rIdx, cIdx) || isAnchorCell(rIdx, cIdx),
              }"
              :style="pointerSurface.surfaceStyle.value"
              :data-r-idx="rIdx"
              :data-c-idx="cIdx"
              :data-row="rIdx"
              :data-col="cIdx"
              :tabindex="getCellTabindex(rIdx, cIdx)"
              @pointerdown="handleCellPointerDown(rIdx, cIdx, $event)"
              @pointermove="handleCellPointerMove($event)"
              @pointerup="handleCellPointerUp(rIdx, cIdx, $event)"
              @pointercancel="handleCellPointerCancel($event)"
              @mousedown="handleCellMouseDownFallback(rIdx, cIdx, $event)"
              @mouseenter="handleCellMouseEnter(rIdx, cIdx)"
              @mouseup="handleCellPointerUp(rIdx, cIdx, $event)"
              @keydown="handleCellKeyDown($event, rIdx, cIdx)"
              @click="
                selectCell(rIdx, cIdx, false);
                handleCellClick(act, visit.visit_name, rIdx, cIdx, $event);
              "
            >
              <input
                type="checkbox"
                class="soa-checkbox"
                :checked="isAssigned(act, visit.visit_name)"
                :aria-label="`Schedule ${act.activity_name} at ${visit.visit_name}`"
                @click.stop="
                  handleCellClick(act, visit.visit_name, rIdx, cIdx, $event)
                "
              />
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<script setup>
import { computed, ref, watch, onUnmounted } from "vue";
import { ClinicalIcon, use2DGrid, usePointerSurface } from "ui";

const props = defineProps({
  activities: {
    type: Array,
    default: () => [],
  },
  visits: {
    type: Array,
    default: () => [],
  },
});

const emit = defineEmits(["update:activities", "add-visit"]);

const localActivities = ref([]);
const matrixContainerRef = ref(null);
const { getCellTabindex, selectCell, handleCellKeyDown } = use2DGrid(
  () => localActivities.value.length,
  () => props.visits.length,
  {
    containerRef: matrixContainerRef,
    onCellAction: (rIdx, cIdx) => {
      const act = localActivities.value[rIdx];
      const visit = props.visits[cIdx];
      if (act && visit) {
        toggleAssignment(act, visit.visit_name);
      }
    },
  }
);
const showAddProcedure = ref(false);
const showAddVisit = ref(false);
const showCloneGroup = ref(false);
const newProcedureName = ref("");
const newProcedureDomain = ref("VS");
const newVisitName = ref("");
const newVisitDay = ref(1);

const cloneSourceDomain = ref("VS");
const cloneNameSuffix = ref("(Cohort B)");

// Selection & Drag State
const isPaintRangeMode = ref(false);
const lastClickedCell = ref(null); // { rIdx, cIdx }
const dragStartCell = ref(null); // { rIdx, cIdx }
const dragCurrentCell = ref(null); // { rIdx, cIdx }
const selectedRangeBounds = ref(null); // { minRow, maxRow, minCol, maxCol }
let suppressNextRangeClick = false;
let lastPointerStreamTime = 0;

const pointerSurface = usePointerSurface({
  mode: () => (isPaintRangeMode.value ? "paint" : "scroll"),
  idleTouchAction: (m) => (m === "paint" ? "none" : "manipulation"),
  activeTouchAction: "none",
  canStartDrag: (event) =>
    isPaintRangeMode.value || event?.pointerType !== "touch",
  preventDefaultOnDrag: (event) =>
    Boolean(isPaintRangeMode.value && event?.pointerType === "touch"),
  capturePointer: (event) =>
    Boolean(isPaintRangeMode.value || event?.pointerType !== "touch"),
  onRangeComplete: ({ start, end }) => {
    selectedRangeBounds.value = {
      minRow: Math.min(start.rIdx, end.rIdx),
      maxRow: Math.max(start.rIdx, end.rIdx),
      minCol: Math.min(start.cIdx, end.cIdx),
      maxCol: Math.max(start.cIdx, end.cIdx),
    };
  },
});

const { isDragging } = pointerSurface;

const togglePaintRangeMode = () => {
  isPaintRangeMode.value = !isPaintRangeMode.value;
  pointerSurface.clearAnchor();
  pointerSurface.cancelDrag();
};

const isAnchorCell = (rIdx, cIdx) => {
  const anchor = pointerSurface.pendingAnchor.value;
  return Boolean(anchor && anchor.rIdx === rIdx && anchor.cIdx === cIdx);
};

watch(
  () => props.activities,
  (newVal) => {
    localActivities.value = JSON.parse(JSON.stringify(newVal || []));
  },
  { immediate: true, deep: true }
);

const isAssigned = (act, visitName) => {
  return (
    Array.isArray(act.assigned_visit_names) &&
    act.assigned_visit_names.includes(visitName)
  );
};

const toggleAssignment = (act, visitName) => {
  if (!act.assigned_visit_names) {
    act.assigned_visit_names = [];
  }
  const idx = act.assigned_visit_names.indexOf(visitName);
  if (idx >= 0) {
    act.assigned_visit_names.splice(idx, 1);
  } else {
    act.assigned_visit_names.push(visitName);
  }
  emit("update:activities", localActivities.value);
};

// Master Row / Column Checkbox Logic
const isRowAllAssigned = (act) => {
  if (!props.visits || props.visits.length === 0) return false;
  return props.visits.every((v) => isAssigned(act, v.visit_name));
};

const isRowPartialAssigned = (act) => {
  if (!props.visits || props.visits.length === 0) return false;
  const count = props.visits.filter((v) =>
    isAssigned(act, v.visit_name)
  ).length;
  return count > 0 && count < props.visits.length;
};

const toggleRowMaster = (act) => {
  const allAssigned = isRowAllAssigned(act);
  if (allAssigned) {
    act.assigned_visit_names = [];
  } else {
    act.assigned_visit_names = props.visits.map((v) => v.visit_name);
  }
  emit("update:activities", localActivities.value);
};

const isColumnAllAssigned = (visitName) => {
  if (!localActivities.value || localActivities.value.length === 0)
    return false;
  return localActivities.value.every((act) => isAssigned(act, visitName));
};

const isColumnPartialAssigned = (visitName) => {
  if (!localActivities.value || localActivities.value.length === 0)
    return false;
  const count = localActivities.value.filter((act) =>
    isAssigned(act, visitName)
  ).length;
  return count > 0 && count < localActivities.value.length;
};

const toggleColumnMaster = (visitName) => {
  const allAssigned = isColumnAllAssigned(visitName);
  for (const act of localActivities.value) {
    if (!act.assigned_visit_names) {
      act.assigned_visit_names = [];
    }
    const idx = act.assigned_visit_names.indexOf(visitName);
    if (allAssigned) {
      if (idx >= 0) act.assigned_visit_names.splice(idx, 1);
    } else {
      if (idx < 0) act.assigned_visit_names.push(visitName);
    }
  }
  emit("update:activities", localActivities.value);
};

const isAllMatrixAssigned = computed(() => {
  if (localActivities.value.length === 0 || props.visits.length === 0)
    return false;
  return localActivities.value.every((act) => isRowAllAssigned(act));
});

const isMatrixPartialAssigned = computed(() => {
  if (localActivities.value.length === 0 || props.visits.length === 0)
    return false;
  const totalCells = localActivities.value.length * props.visits.length;
  const assigned = totalAssignedCells.value;
  return assigned > 0 && assigned < totalCells;
});

const toggleGrandMaster = () => {
  const allAssigned = isAllMatrixAssigned.value;
  const visitNames = props.visits.map((v) => v.visit_name);
  for (const act of localActivities.value) {
    act.assigned_visit_names = allAssigned ? [] : [...visitNames];
  }
  emit("update:activities", localActivities.value);
};

// Range Selection Handlers
const computedRangeBounds = computed(() => {
  if (selectedRangeBounds.value) return selectedRangeBounds.value;
  if (
    isDragging.value &&
    dragStartCell.value &&
    dragCurrentCell.value &&
    (dragStartCell.value.rIdx !== dragCurrentCell.value.rIdx ||
      dragStartCell.value.cIdx !== dragCurrentCell.value.cIdx)
  ) {
    return {
      minRow: Math.min(dragStartCell.value.rIdx, dragCurrentCell.value.rIdx),
      maxRow: Math.max(dragStartCell.value.rIdx, dragCurrentCell.value.rIdx),
      minCol: Math.min(dragStartCell.value.cIdx, dragCurrentCell.value.cIdx),
      maxCol: Math.max(dragStartCell.value.cIdx, dragCurrentCell.value.cIdx),
    };
  }
  return null;
});

const isCellInSelectedRange = (rIdx, cIdx) => {
  const bounds = computedRangeBounds.value;
  if (!bounds) return false;
  return (
    rIdx >= bounds.minRow &&
    rIdx <= bounds.maxRow &&
    cIdx >= bounds.minCol &&
    cIdx <= bounds.maxCol
  );
};

const selectedRangeCellCount = computed(() => {
  const bounds = computedRangeBounds.value;
  if (!bounds) return 0;
  return (
    (bounds.maxRow - bounds.minRow + 1) * (bounds.maxCol - bounds.minCol + 1)
  );
});

const handleCellPointerDown = (rIdx, cIdx, event) => {
  if (
    typeof event?.pointerType === "string" ||
    String(event?.type || "").startsWith("pointer")
  ) {
    lastPointerStreamTime = Date.now();
  }
  if (event?.shiftKey && lastClickedCell.value) {
    // Shift+Click range selection
    selectedRangeBounds.value = {
      minRow: Math.min(lastClickedCell.value.rIdx, rIdx),
      maxRow: Math.max(lastClickedCell.value.rIdx, rIdx),
      minCol: Math.min(lastClickedCell.value.cIdx, cIdx),
      maxCol: Math.max(lastClickedCell.value.cIdx, cIdx),
    };
    return;
  }

  pointerSurface.onPointerDown(event);
  if (!isDragging.value) {
    return;
  }

  dragStartCell.value = { rIdx, cIdx };
  dragCurrentCell.value = { rIdx, cIdx };
  if (!isPaintRangeMode.value || !pointerSurface.pendingAnchor.value) {
    selectedRangeBounds.value = null;
  }
  window.addEventListener("pointerup", handleGlobalPointerUpOnce);
  window.addEventListener("mouseup", handleGlobalPointerUpOnce);
  window.addEventListener("pointercancel", handleGlobalPointerCancelOnce);
};

const handleCellMouseDownFallback = (rIdx, cIdx, event) => {
  if (isDragging.value) return;
  if (Date.now() - lastPointerStreamTime < 800) return;
  handleCellPointerDown(rIdx, cIdx, event);
};

const handleCellPointerMove = (event) => {
  pointerSurface.onPointerMove(event);
  if (isDragging.value) {
    const el = document.elementFromPoint(event.clientX, event.clientY);
    const cellEl = el?.closest(".cell-toggle");
    if (
      cellEl &&
      cellEl.dataset.rIdx !== undefined &&
      cellEl.dataset.cIdx !== undefined
    ) {
      const r = parseInt(cellEl.dataset.rIdx, 10);
      const c = parseInt(cellEl.dataset.cIdx, 10);
      if (!isNaN(r) && !isNaN(c)) {
        dragCurrentCell.value = { rIdx: r, cIdx: c };
      }
    }
  }
};

const handleCellMouseEnter = (rIdx, cIdx) => {
  if (isDragging.value) {
    dragCurrentCell.value = { rIdx, cIdx };
  }
};

const finishPointerDrag = (event) => {
  if (isDragging.value) {
    if (
      dragStartCell.value &&
      dragCurrentCell.value &&
      (dragStartCell.value.rIdx !== dragCurrentCell.value.rIdx ||
        dragStartCell.value.cIdx !== dragCurrentCell.value.cIdx)
    ) {
      selectedRangeBounds.value = {
        minRow: Math.min(dragStartCell.value.rIdx, dragCurrentCell.value.rIdx),
        maxRow: Math.max(dragStartCell.value.rIdx, dragCurrentCell.value.rIdx),
        minCol: Math.min(dragStartCell.value.cIdx, dragCurrentCell.value.cIdx),
        maxCol: Math.max(dragStartCell.value.cIdx, dragCurrentCell.value.cIdx),
      };
      pointerSurface.clearAnchor();
      suppressNextRangeClick = true;
    }
    pointerSurface.onPointerUp(event);
  }
};

const handleGlobalPointerUpOnce = (event) => {
  finishPointerDrag(event);
  window.removeEventListener("pointerup", handleGlobalPointerUpOnce);
  window.removeEventListener("mouseup", handleGlobalPointerUpOnce);
  window.removeEventListener("pointercancel", handleGlobalPointerCancelOnce);
};

const handleGlobalPointerCancelOnce = (event) => {
  pointerSurface.onPointerCancel(event);
  window.removeEventListener("pointerup", handleGlobalPointerUpOnce);
  window.removeEventListener("mouseup", handleGlobalPointerUpOnce);
  window.removeEventListener("pointercancel", handleGlobalPointerCancelOnce);
};

const handleCellPointerUp = (rIdx, cIdx, event) => {
  if (isDragging.value) {
    if (
      dragStartCell.value &&
      (dragStartCell.value.rIdx !== rIdx || dragStartCell.value.cIdx !== cIdx)
    ) {
      selectedRangeBounds.value = {
        minRow: Math.min(dragStartCell.value.rIdx, rIdx),
        maxRow: Math.max(dragStartCell.value.rIdx, rIdx),
        minCol: Math.min(dragStartCell.value.cIdx, cIdx),
        maxCol: Math.max(dragStartCell.value.cIdx, cIdx),
      };
      pointerSurface.clearAnchor();
      suppressNextRangeClick = true;
    }
    pointerSurface.onPointerUp(event);
  }
  finishPointerDrag(event);
};

const handleCellPointerCancel = (event) => {
  pointerSurface.onPointerCancel(event);
};

const handleCellClick = (act, visitName, rIdx, cIdx, event) => {
  if (suppressNextRangeClick) {
    suppressNextRangeClick = false;
    return;
  }
  if (event?.shiftKey && lastClickedCell.value) {
    selectedRangeBounds.value = {
      minRow: Math.min(lastClickedCell.value.rIdx, rIdx),
      maxRow: Math.max(lastClickedCell.value.rIdx, rIdx),
      minCol: Math.min(lastClickedCell.value.cIdx, cIdx),
      maxCol: Math.max(lastClickedCell.value.cIdx, cIdx),
    };
    return;
  }
  if (isPaintRangeMode.value) {
    selectedRangeBounds.value = null;
    pointerSurface.selectTwoTapPoint({ rIdx, cIdx });
    lastClickedCell.value = { rIdx, cIdx };
    return;
  }
  if (
    !selectedRangeBounds.value ||
    (selectedRangeBounds.value && selectedRangeCellCount.value <= 1)
  ) {
    toggleAssignment(act, visitName);
    lastClickedCell.value = { rIdx, cIdx };
  }
};

const applyRangeState = (targetState) => {
  const bounds = computedRangeBounds.value;
  if (!bounds) return;

  for (let r = bounds.minRow; r <= bounds.maxRow; r++) {
    const act = localActivities.value[r];
    if (!act) continue;
    if (!act.assigned_visit_names) act.assigned_visit_names = [];

    for (let c = bounds.minCol; c <= bounds.maxCol; c++) {
      const visit = props.visits[c];
      if (!visit) continue;

      const idx = act.assigned_visit_names.indexOf(visit.visit_name);
      if (targetState && idx < 0) {
        act.assigned_visit_names.push(visit.visit_name);
      } else if (!targetState && idx >= 0) {
        act.assigned_visit_names.splice(idx, 1);
      }
    }
  }

  emit("update:activities", localActivities.value);
};

const clearRangeSelection = () => {
  selectedRangeBounds.value = null;
  dragStartCell.value = null;
  dragCurrentCell.value = null;
  pointerSurface.clearAnchor();
  pointerSurface.cancelDrag();
};

// Procedure Group Batch Cloning
const availableDomains = computed(() => {
  const set = new Set(localActivities.value.map((a) => a.cdash_domain));
  return Array.from(set);
});

const executeProcedureGroupCloning = () => {
  const sourceGroup = localActivities.value.filter(
    (a) => a.cdash_domain === cloneSourceDomain.value
  );
  if (sourceGroup.length === 0) return;

  const newClonedActivities = sourceGroup.map((act) => {
    return {
      activity_name: `${act.activity_name} ${cloneNameSuffix.value.trim()}`,
      cdash_domain: act.cdash_domain,
      biomedical_concept_code: act.biomedical_concept_code,
      assigned_visit_names: [...(act.assigned_visit_names || [])],
    };
  });

  localActivities.value.push(...newClonedActivities);
  showCloneGroup.value = false;
  emit("update:activities", localActivities.value);
};

const totalAssignedCells = computed(() => {
  return localActivities.value.reduce(
    (acc, curr) => acc + (curr.assigned_visit_names?.length || 0),
    0
  );
});

const addCustomProcedure = () => {
  if (!newProcedureName.value.trim()) return;
  localActivities.value.push({
    activity_name: newProcedureName.value.trim(),
    cdash_domain: newProcedureDomain.value,
    biomedical_concept_code: null,
    assigned_visit_names: props.visits.map((v) => v.visit_name),
  });
  newProcedureName.value = "";
  showAddProcedure.value = false;
  emit("update:activities", localActivities.value);
};

const addCustomVisit = () => {
  if (!newVisitName.value.trim()) return;
  emit("add-visit", {
    visit_name: newVisitName.value.trim(),
    epoch_name: "Treatment Epoch",
    target_day: newVisitDay.value || 1,
    window_lower_days: 2,
    window_upper_days: 2,
    is_mandatory: true,
  });
  newVisitName.value = "";
  showAddVisit.value = false;
};

onUnmounted(() => {
  window.removeEventListener("pointerup", handleGlobalPointerUpOnce);
  window.removeEventListener("mouseup", handleGlobalPointerUpOnce);
  window.removeEventListener("pointercancel", handleGlobalPointerCancelOnce);
});
</script>

<style scoped>
.soa-matrix-editor {
  background-color: var(--semantic-color-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md, 8px);
  padding: 16px;
  width: 100%;
  user-select: none;
}

.matrix-toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 16px;
  flex-wrap: wrap;
  gap: 12px;
}

.toolbar-stats {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
  align-items: center;
}

.stat-badge {
  background-color: var(--semantic-color-surface-header);
  border: 1px solid var(--semantic-color-border-control);
  padding: 4px 10px;
  border-radius: 6px;
  font-size: 0.85rem;
  color: var(--semantic-color-text-body);
}

.stat-badge.highlight {
  background-color: var(--semantic-color-success-bg-soft);
  border-color: var(--semantic-color-success-border);
  color: var(--semantic-color-success-dark);
}

.stat-badge.range-badge {
  background-color: var(--semantic-color-info-bg);
  border-color: var(--semantic-color-info-border);
  color: var(--semantic-color-info);
}

.toolbar-actions {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.range-action-banner {
  display: flex;
  justify-content: space-between;
  align-items: center;
  background-color: var(--semantic-color-info-bg);
  border: 1px solid var(--semantic-color-divider-accent);
  border-radius: 6px;
  padding: 8px 14px;
  margin-bottom: 14px;
  flex-wrap: wrap;
  gap: 10px;
}

.range-banner-title {
  font-size: 0.85rem;
  font-weight: 700;
  color: var(--semantic-color-info);
}

.range-banner-buttons {
  display: flex;
  gap: 8px;
}

.inline-add-box {
  display: flex;
  align-items: flex-end;
  gap: 12px;
  background-color: var(--semantic-color-surface-muted);
  border: 1px solid var(--border);
  padding: 12px;
  border-radius: 6px;
  margin-bottom: 16px;
  flex-wrap: wrap;
}

.clone-group-box {
  background-color: var(--semantic-color-success-bg-soft);
  border-color: var(--semantic-color-success-border);
}

.inline-form-group {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.inline-form-group label {
  font-size: 0.75rem;
  font-weight: 600;
  color: var(--semantic-color-text-secondary);
}

.input-text,
.input-select {
  padding: 6px 10px;
  border: 1px solid var(--semantic-color-border-control);
  border-radius: 4px;
  font-size: 0.85rem;
}

.matrix-table-container {
  position: relative;
  overflow-x: auto;
  overflow-y: auto;
  max-height: min(68dvh, 620px);
  border: 1px solid var(--border);
  border-radius: 6px;
  touch-action: auto;
}

.soa-interactive-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.85rem;
  text-align: left;
}

.soa-interactive-table th,
.soa-interactive-table td {
  padding: 10px 12px;
  border: 1px solid var(--border);
}

.col-procedure-header {
  position: sticky;
  left: 0;
  z-index: 2;
  background-color: var(--semantic-color-surface-muted);
  color: var(--text-main);
  font-weight: 700;
  min-width: 260px;
}

.header-with-master {
  display: flex;
  align-items: center;
  gap: 10px;
}

.row-procedure-flex {
  display: flex;
  align-items: center;
  gap: 10px;
}

.col-domain-header {
  background-color: var(--semantic-color-surface-muted);
  width: 70px;
  text-align: center;
  font-weight: 700;
}

.col-visit-header {
  background-color: var(--semantic-color-surface-muted);
  text-align: center;
  min-width: 130px;
}

.visit-header-top {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
}

.visit-header-title {
  font-weight: 600;
  color: var(--semantic-color-text-dark);
}

.visit-header-meta {
  font-size: 0.75rem;
  color: var(--semantic-color-text-secondary);
  margin-top: 2px;
}

.soa-row:hover {
  background-color: var(--semantic-color-surface-muted);
}

.soa-row:hover .cell-procedure-name {
  background-color: var(--semantic-color-surface-muted);
}

.cell-procedure-name {
  position: sticky;
  left: 0;
  z-index: 1;
  background-color: var(--semantic-color-surface);
  font-weight: 500;
}

.cell-toggle.focus-ring-inset:focus-visible {
  outline: var(--focus-ring-width, 3px) solid
    var(--focus-ring-color, var(--semantic-color-accent));
  outline-offset: -3px;
}

.procedure-label {
  display: block;
}

.concept-code-tag {
  display: inline-block;
  font-size: var(--font-size-2xs);
  color: var(--semantic-color-text-secondary);
  background-color: var(--semantic-color-surface-header);
  padding: 2px 6px;
  border-radius: 4px;
  margin-top: 2px;
}

.cell-domain-tag {
  text-align: center;
}

.cdash-badge {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 4px;
  font-size: 0.75rem;
  font-weight: 700;
  background-color: var(--semantic-color-surface-header);
  color: var(--semantic-color-text-body);
}

.cdash-vs {
  background-color: var(--semantic-color-primary-light);
  color: var(--semantic-color-primary);
}
.cdash-eg {
  background-color: var(--semantic-color-warning-bg-badge);
  color: var(--semantic-color-warning);
}
.cdash-lb {
  background-color: var(--semantic-color-purple-bg);
  color: var(--semantic-color-purple-text);
}
.cdash-qs {
  background-color: var(--semantic-color-success-bg);
  color: var(--semantic-color-success);
}
.cdash-pe {
  background-color: var(--semantic-color-error-bg);
  color: var(--semantic-color-error);
}
.cdash-ae {
  background-color: var(--semantic-color-orange-bg);
  color: var(--semantic-color-orange-text);
}
.cdash-dm {
  background-color: var(--semantic-color-surface-header);
  color: var(--semantic-color-text-secondary);
}

.cell-toggle {
  text-align: center;
  cursor: pointer;
  transition: background-color 0.12s ease;
  position: relative;
  min-width: 44px;
  min-height: 44px;
}

.btn-paint-range {
  gap: 6px;
}

.cell-toggle.active {
  background-color: var(--semantic-color-success-bg-soft);
}

.cell-toggle.in-range {
  background-color: var(--semantic-color-info-light) !important;
  outline: 2px solid var(--semantic-color-interactive-primary);
  outline-offset: -2px;
}

.soa-checkbox {
  width: 24px;
  height: 24px;
  min-width: 24px;
  min-height: 24px;
  cursor: pointer;
  accent-color: var(--semantic-color-success);
}

.soa-master-checkbox {
  width: 24px;
  height: 24px;
  min-width: 24px;
  min-height: 24px;
  cursor: pointer;
  accent-color: var(--semantic-color-interactive-primary);
}

.soa-matrix-editor .btn {
  min-height: 44px;
  min-width: 44px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  box-sizing: border-box;
}
</style>
