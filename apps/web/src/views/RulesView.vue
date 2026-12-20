<template>
  <div id="section-rules" class="dashboard-section active">
    <div class="section-header">
      <h1>Interactive Rules Designer</h1>
      <p>
        Declarative visual rule builder supporting skip logic, constraint
        checks, and cross-form edit validations, plus centralized Query
        Life-Cycle management.
      </p>
    </div>

    <!-- Authorization Gating check -->
    <div v-if="!hasEditAccess" class="card rules-gating-banner rules-l-1">
      <div class="rules-gating-content rules-l-2">
        <span class="rules-gating-icon rules-l-3"
          ><ClinicalIcon name="x-circle" :size="16"
        /></span>
        <div>
          <h2 class="rules-gating-title">
            21 CFR Part 11 Role Gating - Access Denied
          </h2>
          <p class="rules-gating-text">
            You do not have the required <strong>STUDY_DESIGNER</strong> or
            <strong>DATA_MANAGER</strong> role to view or interact with clinical
            rules and queries. Please authenticate with an authorized token or
            consult your system administrator.
          </p>
        </div>
      </div>
    </div>

    <!-- Authorized Rules Panel -->
    <div v-else>
      <!-- Sub-Issue 11 Tab Navigation -->
      <div class="tabs-navigation rules-l-4">
        <button
          class="btn tab-btn-rules"
          :style="
            activeTab === 'rules'
              ? 'background-color: var(--primary); color: var(--semantic-color-text-on-primary);'
              : 'background-color: var(--semantic-color-surface-header); color: var(--semantic-color-text-secondary);'
          "
          @click="activeTab = 'rules'"
        >
          Rules Designer Workspace
        </button>
        <button
          class="btn tab-btn-queries"
          :style="
            activeTab === 'queries'
              ? 'background-color: var(--primary); color: var(--semantic-color-text-on-primary);'
              : 'background-color: var(--semantic-color-surface-header); color: var(--semantic-color-text-secondary);'
          "
          @click="activeTab = 'queries'"
        >
          Data Manager Query Dashboard
        </button>
      </div>

      <!-- Tab 1: Rules Designer -->
      <div v-if="activeTab === 'rules'" class="grid-2-responsive">
        <!-- Active Ruleset List -->
        <div class="card rules-l-5">
          <div class="card-title rules-l-6">
            <span>Study Active Ruleset</span>
            <span v-if="loadingRules" class="rules-l-7">Loading...</span>
          </div>

          <!-- Connection Error Banner if any -->
          <div v-if="connectionError" class="rules-l-8">
            <strong>API Mode Degraded:</strong> Running in Local Sandbox VM.
            Sync with GxP Server offline.
          </div>

          <div class="rules-l-9">
            <div v-if="activeRules.length === 0" class="rules-l-10">
              No active rules configured. Click "Create New Rule" to get
              started.
            </div>
            <div v-else>
              <div
                v-for="rule in activeRules"
                :key="rule.id"
                class="rule-card rule-card-item"
              >
                <div class="rule-card-header">
                  <strong class="rules-l-11">{{ rule.id }}</strong>
                  <div class="rules-l-12">
                    <button
                      class="btn rules-l-13"
                      @click="openRuleEditor(rule)"
                    >
                      Edit
                    </button>
                    <button
                      class="btn rules-l-14"
                      @click="promptDeleteRule(rule.id)"
                    >
                      Delete
                    </button>
                  </div>
                </div>
                <div class="rules-l-15">
                  <div class="rules-l-16">
                    <strong>Type:</strong>
                    <span class="badge rules-l-17">{{ rule.type }}</span>
                  </div>
                  <div v-if="rule.type === 'skip_logic'">
                    <strong>Action:</strong> {{ rule.action }} field
                    <code>{{ rule.target_field }}</code>
                  </div>
                  <div v-else-if="rule.type === 'constraint'">
                    <strong>Target Field:</strong>
                    <code>{{ rule.target_field }}</code> <br />
                    <strong>Discrepancy Message:</strong>
                    <span class="rules-l-18">"{{ rule.query_message }}"</span>
                  </div>
                  <div v-else-if="rule.type === 'cross_form_check'">
                    <strong>Discrepancy Message:</strong>
                    <span class="rules-l-18">"{{ rule.query_message }}"</span>
                  </div>
                </div>
                <div class="rules-l-19">
                  <strong>XPath:</strong>
                  {{ rule.compiled_xpath || rule.xpath || "(Not compiled)" }}
                </div>
              </div>
            </div>
          </div>

          <div class="rules-l-20">
            <button
              class="btn btn-primary rules-l-21"
              @click="openRuleEditor(null)"
            >
              <span><ClinicalIcon name="plus" :size="16" /></span> Create New
              Rule
            </button>
          </div>
        </div>

        <!-- Rules Editor Workspace -->
        <div v-if="showEditor" class="card rules-l-22">
          <div class="card-title rules-l-23">
            {{ editingRuleId ? "Edit Clinical Rule" : "Compose Clinical Rule" }}
          </div>

          <div class="rules-l-24">
            <!-- Reusable Rule Editor Widget -->
            <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
            <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
            <div
              class="rule-editor-wrapper"
              @click="handleEditorClick"
              @change="handleEditorChange"
              @input="handleEditorInput"
              v-html="ruleEditorHtml"
            />

            <!-- Live Compilation & GxP Verification Preview -->
            <fieldset class="rules-l-25">
              <legend class="rules-l-26">
                Live Compilation &amp; GxP Verification Preview
              </legend>
              <div class="rules-l-27">
                <div class="rules-l-28">Compiled XPath Expression:</div>
                <div class="rules-l-29">
                  {{ previewXpath || "(No conditions added)" }}
                </div>

                <div class="rules-l-28">Validation Feedback:</div>
                <div
                  v-if="previewFailures.length > 0"
                  style="
                    color: var(--error);
                    font-weight: 600;
                    margin-bottom: 8px;
                  "
                >
                  <div v-for="(f, i) in previewFailures" :key="i">
                    {{ f }}
                  </div>
                </div>
                <div v-else class="rules-l-30">
                  CDASH Field &amp; Pydantic Schema Aligned.
                </div>

                <div
                  v-if="previewCircularCycles.length > 0"
                  style="color: var(--error); font-weight: 600"
                >
                  <div v-for="(c, i) in previewCircularCycles" :key="i">
                    {{ c }}
                  </div>
                </div>
              </div>
            </fieldset>
          </div>

          <!-- Editor Actions -->
          <div class="rules-l-31">
            <button class="btn rules-l-32" @click="showEditor = false">
              Cancel
            </button>
            <button class="btn btn-primary rules-l-32" @click="promptSaveRule">
              Save Signed Rule
            </button>
          </div>
        </div>
      </div>

      <!-- Tab 2: Query Life-Cycle Dashboard & History Viewer (Sub-Issue 11) -->
      <div v-else-if="activeTab === 'queries'" class="card">
        <div class="card-title rules-l-6">
          <span>Study Query Life-Cycle Dashboard</span>
          <div class="rules-l-20">
            <button
              class="btn btn-secondary rules-l-33"
              @click="exportQueries('JSON')"
            >
              Export JSON
            </button>
            <button
              class="btn btn-primary rules-l-33"
              @click="exportQueries('CSV')"
            >
              Export CSV
            </button>
          </div>
        </div>
        <p class="rules-l-34">
          Review, manage, and audit clinical query states (OPEN, ANSWERED,
          REOPENED, CLOSED) across all trial subjects.
        </p>

        <!-- Coding Dictionary Lookup Area -->
        <div class="rules-l-35">
          <h2 class="rules-l-36">Coding Dictionary Lookup Tool</h2>
          <div class="rules-l-37">
            <input
              id="dm-dict-lookup-input"
              v-model="dictQuery"
              type="text"
              placeholder="Search dictionaries (MedDRA/WHODrug/NCI EVS)..."
              class="rules-l-38"
            />
            <button class="btn btn-primary rules-l-39" @click="searchDict">
              Search Dictionary
            </button>
          </div>
          <div
            v-if="dictSearching || codingStore.isSearching"
            class="rules-l-40"
          >
            Querying dictionaries...
          </div>
          <div
            v-else-if="codingStore.error"
            class="dict-search-error-alert card rules-l-41"
          >
            {{ codingStore.error }}
          </div>
          <div
            v-else-if="dictResults.length > 0"
            style="
              max-height: 150px;
              overflow-y: auto;
              background: var(--semantic-color-surface);
              border: 1px solid var(--border);
              border-radius: 4px;
              padding: 8px;
            "
          >
            <div v-for="r in dictResults" :key="r.code" class="rules-l-42">
              <strong class="rules-l-43">{{ r.code }}</strong> -
              {{ r.name }} ({{ r.dictionary }})
            </div>
          </div>
        </div>

        <!-- Anomaly Detection Trigger & Query Filter Bar -->
        <div class="rules-l-44">
          <div class="rules-l-45">
            <button
              class="btn btn-sm rules-l-46"
              :class="
                queryFilterStatus === 'ALL' ? 'btn-primary' : 'btn-secondary'
              "
              @click="queryFilterStatus = 'ALL'"
            >
              All Queries ({{ dashboardQueries.length }})
            </button>
            <button
              class="btn btn-sm rules-l-46"
              :class="
                queryFilterStatus === 'CANDIDATE'
                  ? 'btn-primary'
                  : 'btn-secondary'
              "
              @click="queryFilterStatus = 'CANDIDATE'"
            >
              Staged Anomaly Candidates ({{ countCandidateQueries }})
            </button>
            <button
              class="btn btn-sm rules-l-46"
              :class="
                queryFilterStatus === 'OPEN' ? 'btn-primary' : 'btn-secondary'
              "
              @click="queryFilterStatus = 'OPEN'"
            >
              Open ({{ countOpenQueries }})
            </button>
            <button
              class="btn btn-sm rules-l-46"
              :class="
                queryFilterStatus === 'ANSWERED'
                  ? 'btn-primary'
                  : 'btn-secondary'
              "
              @click="queryFilterStatus = 'ANSWERED'"
            >
              Answered ({{ countAnsweredQueries }})
            </button>
            <button
              class="btn btn-sm rules-l-46"
              :class="
                queryFilterStatus === 'CLOSED' ? 'btn-primary' : 'btn-secondary'
              "
              @click="queryFilterStatus = 'CLOSED'"
            >
              Closed ({{ countClosedQueries }})
            </button>
          </div>

          <button
            class="btn btn-sm btn-primary rules-l-47"
            @click="triggerAnomalyScan"
          >
            <span> Run Cross-Domain Anomaly Scan</span>
          </button>
        </div>

        <!-- Queries Table -->
        <table class="clinical-visit-matrix rules-l-48">
          <thead>
            <tr>
              <th scope="col">ID</th>
              <th scope="col">Subject / Visit</th>
              <th scope="col">Field</th>
              <th scope="col">Discrepancy Message / Responses</th>
              <th scope="col">Status</th>
              <th scope="col">Actions</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="q in filteredQueries" :key="q.id">
              <td>
                <strong class="rules-l-49">{{ q.id }}</strong>
                <div v-if="q.origin === 'AI_ASSISTED'" class="rules-l-50">
                  <AiLabel label="AI-assisted" />
                </div>
                <div
                  v-else-if="
                    q.origin === 'ANOMALY_DETECTOR' ||
                    q.query_type === 'CROSS_DOMAIN_ANOMALY'
                  "
                  class="rules-l-50"
                >
                  <span class="clinical-badge clinical-badge--warning">
                    <ClinicalIcon name="alert-triangle" :size="16" />
                    CROSS-DOMAIN
                  </span>
                </div>
              </td>
              <td>
                {{ q.subjectId || q.subject_id }} /
                {{ q.visitId || q.visit_id || "N/A" }}
              </td>
              <td>
                <code>{{ q.fieldId || q.test_code }}</code>
              </td>
              <td>
                <div><strong>Query:</strong> {{ q.message }}</div>
                <div
                  v-if="q.explanation && q.explanation !== q.message"
                  class="rules-l-51"
                >
                  <em>Details:</em> {{ q.explanation }}
                </div>
                <div v-if="q.response" class="rules-l-52">
                  <strong>Response:</strong> "{{ q.response }}" (Responded by:
                  {{ q.respondedBy }} on {{ q.respondedAt }})
                </div>
                <div v-if="q.closedBy" class="rules-l-53">
                  <strong>Closed:</strong> by {{ q.closedBy }} on
                  {{ q.closedAt }}
                </div>
              </td>
              <td>
                <span class="badge" :class="getBadgeClass(q.status)">{{
                  q.status
                }}</span>
              </td>
              <td>
                <div v-if="q.status === 'CANDIDATE'" class="rules-l-12">
                  <button
                    class="btn btn-sm btn-primary rules-l-54"
                    @click="promptAdjudicateCandidate"
                  >
                    Approve (Open)
                  </button>
                  <button
                    class="btn btn-sm rules-l-55"
                    @click="promptAdjudicateCandidate"
                  >
                    Dismiss
                  </button>
                </div>
                <div v-else-if="q.status === 'ANSWERED'" class="rules-l-12">
                  <button
                    class="btn btn-sm btn-success rules-l-54"
                    @click="promptUpdateQueryState(q, 'CLOSED')"
                  >
                    Close
                  </button>
                  <button
                    class="btn btn-sm rules-l-54"
                    @click="promptUpdateQueryState(q, 'REOPENED')"
                  >
                    Reopen
                  </button>
                </div>
                <div v-else-if="q.status === 'OPEN'" class="rules-l-12">
                  <button
                    class="btn btn-sm btn-secondary rules-l-54"
                    @click="promptUpdateQueryState(q, 'ANSWERED')"
                  >
                    Add Response
                  </button>
                </div>
                <div v-else>-</div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- Reason for Change Modal Dialog -->
    <ReasonModal
      :show="showReasonModal"
      title="Reason for Change Required"
      description="To comply with 21 CFR Part 11 / EU Annex 11, you must document a reason for changing this clinical data check rule."
      :options="rulesReasonOptions"
      default-option="Initial Entry"
      @confirm="confirmChangeReason"
      @cancel="closeReasonModal"
    />
  </div>
</template>

<script setup>
import { encodeChangeReason } from "../api/changeReason";
import { ref, computed, onMounted, watch } from "vue";
import AiLabel from "../components/ai/AiLabel.vue";
import { useClinicalStore } from "../stores/clinical";
import { useAuthStore } from "../stores/auth";
import { useCodingStore } from "../stores/coding";
import { useToastStore } from "../stores/toasts.js";
import { useErrorPresenter } from "../composables/useErrorPresenter";
import { rulesApi } from "@/api/rulesApi";
import ReasonModal from "../components/ReasonModal.vue";
import {
  allowUnbackedAction,
  refuseUnbackedAction,
} from "../utils/unbackedActions.js";
import {
  createRuleEditorHTML,
  serializeConditionsTree,
  deserializeConditionsTree,
} from "ui/builders";
import { canonicalSerialize, sha256 } from "ui/signing";
import { ClinicalIcon } from "ui/components";
import { isDemoBuild } from "../utils/demoMode.js";
import {
  deriveStudyFormsFromUsdm,
  deriveStudyFieldsFromUsdm,
  buildRuleAssurancePayload,
  validateRuleAssuranceLocally,
  runRuleDryRunPreview,
} from "../composables/useRulesAssurance.js";

const rulesReasonOptions = [
  { value: "Initial Entry", text: "Initial Data Entry" },
  { value: "Typographical Error", text: "Correction of typographical error" },
  { value: "Re-measurement", text: "Re-measurement of vitals" },
  { value: "Transcription Error", text: "Correction of transcription error" },
  { value: "Protocol Amendment", text: "Protocol Amendment / Update" },
  { value: "Other", text: "Other (specify below)" },
];

const store = useClinicalStore();
const authStore = useAuthStore();
const codingStore = useCodingStore();
const toasts = useToastStore();
const { presentError } = useErrorPresenter();

// Sub-Issue 11 States
const activeTab = ref("rules"); // 'rules', 'queries'
const dictQuery = ref("");
const dictSearching = ref(false);
const dictResults = ref([]);
const queryFilterStatus = ref("ALL"); // 'ALL', 'CANDIDATE', 'OPEN', 'ANSWERED', 'CLOSED'

const dashboardQueries = ref([
  {
    id: "q-cand-1",
    subjectId: "SUBJ-003",
    visitId: "Week4",
    fieldId: "AESEV",
    status: "CANDIDATE",
    origin: "ANOMALY_DETECTOR",
    query_type: "CROSS_DOMAIN_ANOMALY",
    message:
      "Severe Adverse Event 'Hepatotoxicity' recorded without concomitant medication.",
    explanation:
      "Subject has severe AE without corresponding CM domain record to manage condition.",
    createdBy: "ANOMALY_DETECTOR_WORKER",
    createdAt: new Date().toISOString().slice(0, 10),
  },
  {
    id: "q-1",
    subjectId: "SUBJ-001",
    visitId: "Screening",
    fieldId: "pulse",
    status: "OPEN",
    message: "Pulse is 190. Please re-measure.",
    createdBy: "CRA",
    createdAt: new Date().toISOString().slice(0, 10),
  },
  {
    id: "q-2",
    subjectId: "SUBJ-002",
    visitId: "Week2",
    fieldId: "vssbp",
    status: "ANSWERED",
    message: "Systolic BP out of logic constraint range.",
    response: "Re-measured and confirmed correct.",
    respondedBy: "CRC",
    respondedAt: new Date().toISOString().slice(0, 10),
  },
  {
    id: "q-3",
    subjectId: "SUBJ-001",
    visitId: "Screening",
    fieldId: "vsdpb",
    status: "CLOSED",
    message: "Diastolic value missing.",
    response: "Entered 80 mmHg.",
    closedBy: "DM",
    closedAt: new Date().toISOString().slice(0, 10),
  },
]);

const countCandidateQueries = computed(() => {
  return dashboardQueries.value.filter((q) => q.status === "CANDIDATE").length;
});

const countOpenQueries = computed(() => {
  return dashboardQueries.value.filter((q) => q.status === "OPEN").length;
});

const countAnsweredQueries = computed(() => {
  return dashboardQueries.value.filter((q) => q.status === "ANSWERED").length;
});

const countClosedQueries = computed(() => {
  return dashboardQueries.value.filter((q) => q.status === "CLOSED").length;
});

const filteredQueries = computed(() => {
  if (queryFilterStatus.value === "ALL") return dashboardQueries.value;
  return dashboardQueries.value.filter(
    (q) => q.status === queryFilterStatus.value
  );
});

function getBadgeClass(status) {
  if (status === "CANDIDATE") return "lookup-candidate";
  if (status === "OPEN") return "lookup-invalid";
  if (status === "ANSWERED") return "lookup-degraded";
  if (status === "CLOSED") return "lookup-valid";
  return "";
}

// State-machine transition & GxP Change capture
const pendingQueryStateTransition = ref(null);

function promptUpdateQueryState(query, nextState) {
  pendingQueryStateTransition.value = { query, nextState };
  showReasonModal.value = true;
}

function promptAdjudicateCandidate() {
  // Candidate queries are adjudicated by the anomaly service, which no Cadence service serves yet: nothing
  // changes, in any build (#4829).
  refuseUnbackedAction("Adjudicating a candidate query");
}

function triggerAnomalyScan() {
  // No Cadence service runs the cross-domain anomaly scan yet; nothing is scanned in any build (#4829).
  refuseUnbackedAction("Scanning for cross-domain anomalies");
}

// Search Terminology / Coding Dictionary lookups
async function searchDict() {
  if (!dictQuery.value || !dictQuery.value.trim()) {
    dictResults.value = [];
    return;
  }
  dictSearching.value = true;
  try {
    await codingStore.searchDictionary({
      term: dictQuery.value.trim(),
      version: "26.0",
    });
    if (codingStore.error) {
      dictResults.value = [];
    } else {
      const matches = codingStore.dictionarySearchResults || [];
      dictResults.value = matches.map((m) => ({
        code: m.code || m.llt_code || m.pt_code || "",
        name: m.name || m.llt_name || m.pt_name || m.preferred_name || "",
        dictionary:
          m.dictionary || (m.version ? `MedDRA v${m.version}` : "MedDRA v26.0"),
      }));
    }
  } catch (err) {
    console.warn("Dictionary search failed:", err);
    dictResults.value = [];
  } finally {
    dictSearching.value = false;
  }
}

function exportQueries(format) {
  const filename = `query_history_export.${format.toLowerCase()}`;
  let content;
  let mimeType;

  if (format === "JSON") {
    content = JSON.stringify(dashboardQueries.value, null, 2);
    mimeType = "application/json";
  } else {
    // CSV export
    const headers = [
      "ID",
      "Subject",
      "Visit",
      "Field",
      "Status",
      "Message",
      "Response",
    ];
    const rows = dashboardQueries.value.map((q) => [
      q.id,
      q.subjectId,
      q.visitId,
      q.fieldId,
      q.status,
      q.message,
      q.response || "",
    ]);
    content = [
      headers.join(","),
      ...rows.map((r) =>
        r.map((v) => `"${String(v).replace(/"/g, '""')}"`).join(",")
      ),
    ].join("\n");
    mimeType = "text/csv";
  }

  const blob = new Blob([content], { type: mimeType });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  document.body.removeChild(a);
  URL.revokeObjectURL(url);
  toasts.push({
    tone: "success",
    title: "Queries Exported",
    message: `Queries exported as ${format} successfully!`,
  });
}

// Standard CDASH mock structures aligned with index.js legacy logic and backend visits
const mockStudyForms = [
  { id: "form_dm", name: "Demographics" },
  { id: "form_vs", name: "Vital Signs" },
  { id: "form_ae", name: "Adverse Events" },
  { id: "visit_1", name: "Visit 1" },
];

const mockStudyFields = [
  { id: "act_1", name: "Blood Draw (act_1)", formId: "visit_1" },
  { id: "act_2", name: "Vitals (act_2)", formId: "visit_1" },
  { id: "brthdt", name: "Date of Birth (brthdt)", formId: "form_dm" },
  { id: "sex", name: "Sex at Birth (sex)", formId: "form_dm" },
  { id: "vssbp", name: "Systolic BP (vssbp)", formId: "form_vs" },
  { id: "vsdpb", name: "Diastolic BP (vsdpb)", formId: "form_vs" },
  { id: "pulse", name: "Pulse Rate (pulse)", formId: "form_vs" },
  { id: "aeterm", name: "Adverse Event Term (aeterm)", formId: "form_ae" },
];

const studyForms = computed(() =>
  isDemoBuild() ? mockStudyForms : deriveStudyFormsFromUsdm(store.currentUsdm)
);

const studyFields = computed(() =>
  isDemoBuild()
    ? mockStudyFields
    : deriveStudyFieldsFromUsdm(store.currentUsdm, store.ecrfFields)
);

const knownFieldIds = computed(() => studyFields.value.map((f) => f.id));

// Authorization gating
const hasEditAccess = computed(() => {
  // Check if user has sponsor_designer, data_manager, sponsor_admin or admin roles
  return authStore.normalizedRoles.some(
    (role) =>
      role === "sponsor_designer" ||
      role === "data_manager" ||
      role === "sponsor_admin" ||
      role === "admin"
  );
});

// Component state
const activeRules = ref([]);
const loadingRules = ref(false);
const connectionError = ref(false);
const showEditor = ref(false);

// Editor Form state
const editingRuleId = ref(null);
const ruleType = ref("skip_logic");
const targetField = ref("");
const ruleAction = ref("show");
const targetForm = ref("");
const queryMessage = ref("");
const matchOperator = ref("and");
const conditions = ref([]);
const numericMin = ref("");
const numericMax = ref("");
const derivedDependencies = ref("");

// Preview state
const previewXpath = ref("");
const previewFailures = ref([]);
const previewCircularCycles = ref([]);

// Reason Modal state
const showReasonModal = ref(false);
const pendingAction = ref(null); // { type: 'save' | 'delete' | 'query_state', ruleId?: string, payload?: any }

// Reusable rule-builder widget reactive state bridge
const ruleEditorHtml = computed(() => {
  return createRuleEditorHTML(studyForms.value, studyFields.value, {
    conditions: conditions.value,
    matchOperator: matchOperator.value,
    ruleType: ruleType.value,
    targetField: targetField.value,
    ruleAction: ruleAction.value,
    targetForm: targetForm.value,
    queryMessage: queryMessage.value,
    numericMin: numericMin.value,
    numericMax: numericMax.value,
    derivedDependencies: derivedDependencies.value,
  });
});

function handleEditorClick(e) {
  const target = e.target;
  const action = target.getAttribute("data-action");
  const indexAttr = target.getAttribute("data-index");
  const index = indexAttr !== null ? parseInt(indexAttr, 10) : null;

  if (action === "add-condition") {
    addConditionRow();
  } else if (action === "remove-condition" && index !== null && !isNaN(index)) {
    removeConditionRow(index);
  }
}

function handleEditorChange(e) {
  const target = e.target;
  const indexAttr = target.getAttribute("data-index");
  const index = indexAttr !== null ? parseInt(indexAttr, 10) : null;

  if (target.classList.contains("rule-type-selector")) {
    ruleType.value = target.value;
    handleTypeChange();
  } else if (target.classList.contains("target-field-selector")) {
    targetField.value = target.value;
  } else if (target.classList.contains("rule-action-selector")) {
    ruleAction.value = target.value;
  } else if (target.classList.contains("target-form-selector")) {
    targetForm.value = target.value;
  } else if (target.classList.contains("match-operator-selector")) {
    matchOperator.value = target.value;
  } else if (index !== null && !isNaN(index) && conditions.value[index]) {
    if (target.classList.contains("cond-form")) {
      conditions.value[index].formId = target.value;
    } else if (target.classList.contains("cond-field")) {
      conditions.value[index].fieldId = target.value;
    } else if (target.classList.contains("cond-operator")) {
      conditions.value[index].operator = target.value;
    } else if (target.classList.contains("cond-right-type")) {
      conditions.value[index].rightType = target.value;
    } else if (target.classList.contains("cond-right-field")) {
      conditions.value[index].rightFieldId = target.value;
    }
  }
}

function handleEditorInput(e) {
  const target = e.target;
  const indexAttr = target.getAttribute("data-index");
  const index = indexAttr !== null ? parseInt(indexAttr, 10) : null;

  if (target.classList.contains("query-message-input")) {
    queryMessage.value = target.value;
  } else if (target.classList.contains("numeric-min-input")) {
    numericMin.value = target.value;
  } else if (target.classList.contains("numeric-max-input")) {
    numericMax.value = target.value;
  } else if (target.classList.contains("derived-dependencies-input")) {
    derivedDependencies.value = target.value;
  } else if (index !== null && !isNaN(index) && conditions.value[index]) {
    if (target.classList.contains("cond-right-value")) {
      conditions.value[index].rightValue = target.value;
    }
  }
}
/**
 * Headers for a rules API call. The browser sends only the user's change reason: the gateway strips every
 * identity header (X-User-Id, X-User-Roles, X-Gateway-Signature, ...) from inbound requests and re-issues them,
 * HMAC-signed, from the validated OIDC token (#4523). A browser must never hold the gateway signing secret.
 */
function changeReasonHeaders(changeReason = "") {
  return changeReason
    ? { "X-Change-Reason": encodeChangeReason(changeReason) }
    : {};
}

// Fetch active rules from backend REST API
async function fetchRules() {
  loadingRules.value = true;
  connectionError.value = false;
  try {
    const response = await rulesApi.listStudyRules("study_1");
    activeRules.value = response;
  } catch (err) {
    console.warn(
      "Failed to fetch active rules from REST backend, falling back to empty:",
      err
    );
    connectionError.value = true;
    activeRules.value = [];
  } finally {
    loadingRules.value = false;
  }
}

// Conditions management
function addConditionRow() {
  conditions.value.push({
    formId: "",
    fieldId: "",
    operator: "==",
    rightType: "constant",
    rightValue: "",
    rightFieldId: "",
  });
}

function removeConditionRow(index) {
  conditions.value.splice(index, 1);
  if (conditions.value.length === 0) {
    addConditionRow();
  }
}

function handleTypeChange() {
  if (ruleType.value === "skip_logic") {
    queryMessage.value = "";
    ruleAction.value = "show";
  } else {
    ruleAction.value = "show";
    targetForm.value = "";
    if (ruleType.value === "constraint" && !queryMessage.value) {
      queryMessage.value = "Value is out of range.";
    } else if (ruleType.value === "cross_form_check" && !queryMessage.value) {
      queryMessage.value = "Discrepancy detected across study forms.";
    }
  }
}

// Serialize vue forms to Pydantic Expression tree
function serializeConditions() {
  return serializeConditionsTree(conditions.value, matchOperator.value);
}

function buildRulePayload() {
  return buildRuleAssurancePayload({
    ruleType: ruleType.value,
    targetField: targetField.value,
    targetForm: targetForm.value,
    ruleAction: ruleAction.value,
    queryMessage: queryMessage.value,
    numericMin: numericMin.value,
    numericMax: numericMax.value,
    derivedDependencies: derivedDependencies.value,
    condition: serializeConditions(),
    knownFieldIds: knownFieldIds.value,
    activeRules: activeRules.value,
    editingRuleId: editingRuleId.value,
  });
}

function runLocalAssuranceValidation(payload) {
  return validateRuleAssuranceLocally(
    payload,
    knownFieldIds.value,
    editingRuleId.value
  );
}

// Dry-run preview REST API compilation
async function triggerPreview() {
  const payload = buildRulePayload();
  const localCheck = runLocalAssuranceValidation(payload);
  const result = await runRuleDryRunPreview(
    rulesApi,
    "study_1",
    payload,
    localCheck
  );
  previewXpath.value = result.xpath;
  previewFailures.value = result.failures;
  previewCircularCycles.value = result.cycles;
}

function openRuleEditor(rule = null) {
  if (rule) {
    editingRuleId.value = rule.id;
    ruleType.value = rule.type;
    targetField.value = rule.target_field || "";
    ruleAction.value = rule.action || "show";
    targetForm.value = rule.target_form || "";
    queryMessage.value = rule.query_message || "";
    numericMin.value =
      rule.numeric_bounds?.min != null ? String(rule.numeric_bounds.min) : "";
    numericMax.value =
      rule.numeric_bounds?.max != null ? String(rule.numeric_bounds.max) : "";
    derivedDependencies.value = Array.isArray(rule.dependencies)
      ? rule.dependencies.join(", ")
      : "";

    const deserialized = deserializeConditionsTree(rule.condition);
    conditions.value = deserialized.conditions;
    matchOperator.value = deserialized.matchOperator;

    if (conditions.value.length === 0) {
      addConditionRow();
    }
  } else {
    editingRuleId.value = null;
    ruleType.value = "skip_logic";
    targetField.value = "";
    ruleAction.value = "show";
    targetForm.value = "";
    queryMessage.value = "";
    numericMin.value = "";
    numericMax.value = "";
    derivedDependencies.value = "";
    conditions.value = [];
    matchOperator.value = "and";
    addConditionRow();
  }
  showEditor.value = true;
  triggerPreview();
}

// GxP Change Modal Actions
function promptSaveRule() {
  if (ruleType.value !== "cross_form_check" && !targetField.value) {
    toasts.push({
      tone: "warning",
      title: "Target Field Required",
      message: "Please select a target field!",
    });
    return;
  }
  if (ruleType.value === "constraint" && !queryMessage.value) {
    toasts.push({
      tone: "warning",
      title: "Query Message Required",
      message: "Please provide an auto-query message!",
    });
    return;
  }
  if (ruleType.value === "cross_form_check" && !queryMessage.value) {
    toasts.push({
      tone: "warning",
      title: "Query Message Required",
      message: "Please provide an auto-query message!",
    });
    return;
  }

  const payload = buildRulePayload();
  const localCheck = runLocalAssuranceValidation(payload);
  previewFailures.value = localCheck.failures;
  previewCircularCycles.value = localCheck.cycles;

  if (localCheck.failures.length > 0 || localCheck.cycles.length > 0) {
    const firstIssue =
      localCheck.cycles[0] ||
      localCheck.failures[0] ||
      "Rule failed kernel assurance validation.";
    toasts.push({
      tone: "error",
      title: "Rule Validation Blocked",
      message: firstIssue,
    });
    return;
  }

  pendingAction.value = {
    type: "save",
    payload,
  };
  showReasonModal.value = true;
}

function promptDeleteRule(ruleId) {
  pendingAction.value = {
    type: "delete",
    ruleId,
  };
  showReasonModal.value = true;
}

function closeReasonModal() {
  showReasonModal.value = false;
  pendingAction.value = null;
  pendingQueryStateTransition.value = null;
}

async function confirmChangeReason(reasonText) {
  const action = pendingAction.value;

  // Handle Query State Transition inside confirmation
  if (pendingQueryStateTransition.value) {
    const { query, nextState } = pendingQueryStateTransition.value;
    // #4827: these queries are not the Execution service's, so a transition here would be recorded nowhere.
    if (!allowUnbackedAction(`Moving query ${query.id} to ${nextState}`)) {
      pendingQueryStateTransition.value = null;
      showReasonModal.value = false;
      return;
    }
    query.status = nextState;

    if (nextState === "CLOSED") {
      query.closedBy = authStore.userId || "dm.lead";
      query.closedAt = new Date().toISOString().slice(0, 10);
    } else if (nextState === "ANSWERED") {
      query.response = "Response added by Data Manager.";
      query.respondedBy = authStore.userId || "dm.lead";
      query.respondedAt = new Date().toISOString().slice(0, 10);
    }

    await store.addLedgerBlock(
      "QUERY_TRANSITION",
      { queryId: query.id, nextState },
      reasonText
    );

    pendingQueryStateTransition.value = null;
    showReasonModal.value = false;
    toasts.push({
      tone: "success",
      title: "Query Status Updated",
      message: `Query status successfully transitioned to ${nextState} and logged!`,
    });
    return;
  }

  if (!action) return;

  try {
    if (action.type === "save") {
      const isEdit = !!editingRuleId.value;
      const signedHeaders = changeReasonHeaders(reasonText);

      let saved;
      try {
        if (isEdit) {
          saved = await rulesApi.updateStudyRule(
            "study_1",
            editingRuleId.value,
            action.payload,
            reasonText
          );
        } else {
          saved = await rulesApi.createStudyRule(
            "study_1",
            action.payload,
            reasonText
          );
        }
      } catch (err) {
        // Never record a rule the backend did not store (#4523); the editor and dialog stay open for a retry.
        toasts.apiError("Rule save failed", err);
        return;
      }

      // A content digest, not a signature: the browser holds no signing key (#4765). The server-side audit
      // trail is the authoritative, signed record of this change.
      const payloadSha256 = await sha256(canonicalSerialize(action.payload));

      // Sync verified record into compliance ledger
      await store.addLedgerBlock(
        "RULE_SAVE",
        {
          ruleId: saved.id,
          type: saved.type,
          xpath: saved.compiled_xpath || previewXpath.value,
          payloadSha256,
          payload: action.payload,
          headers: signedHeaders,
        },
        reasonText
      );

      toasts.push({
        tone: "success",
        title: "Rule Saved",
        message: "Rule saved.",
      });
    } else if (action.type === "delete") {
      const signedHeaders = changeReasonHeaders(reasonText);
      try {
        await rulesApi.deleteStudyRule("study_1", action.ruleId, reasonText);
      } catch (err) {
        // The rule was not deleted: no RULE_DELETE ledger block, no success toast (#4523).
        toasts.apiError("Rule deletion failed", err);
        return;
      }

      // Sync deletion block
      await store.addLedgerBlock(
        "RULE_DELETE",
        {
          ruleId: action.ruleId,
          headers: signedHeaders,
        },
        reasonText
      );

      toasts.push({
        tone: "success",
        title: "Rule Deleted",
        message: "Rule successfully soft-deleted!",
      });
    }

    showEditor.value = false;
    showReasonModal.value = false;
    pendingAction.value = null;
    await fetchRules();
  } catch (err) {
    presentError(err, {
      title: "GxP Transaction Aborted",
      fallback: "GxP transaction aborted.",
    });
  }
}

// Dynamic watchers to trigger live preview
watch(
  () => conditions.value,
  () => {
    triggerPreview();
  },
  { deep: true }
);

watch(
  [
    ruleType,
    targetField,
    ruleAction,
    targetForm,
    queryMessage,
    matchOperator,
    numericMin,
    numericMax,
    derivedDependencies,
  ],
  () => {
    triggerPreview();
  }
);

onMounted(async () => {
  if (hasEditAccess.value) {
    await fetchRules();
  }
});
</script>

<style scoped src="./rulesView.css"></style>
