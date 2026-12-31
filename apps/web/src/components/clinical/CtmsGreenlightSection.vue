<template>
  <section
    id="ctms-greenlight-section"
    class="card ctms-section"
    aria-labelledby="ctms-greenlight-title"
  >
    <div class="section-header-row">
      <div>
        <h3 id="ctms-greenlight-title" class="card-title" tabindex="-1">
          Startup readiness
        </h3>
        <p class="section-subtitle">
          Six-facet country and site greenlight checklist and Part 11 readiness
          certification.
        </p>
      </div>
    </div>

    <CtmsSectionScopeBar
      v-model:study="studyInput"
      v-model:site="siteInput"
      prefix="greenlight"
      form-id="greenlight-scope-form"
      aria-label="Startup readiness scope"
      :show-study-input="!isStudyLocked"
      site-label="Site (optional for matrix)"
      :assigned-studies="assignedStudies"
      :assigned-sites="assignedSites"
      submit-id="btn-load-greenlight"
      :submit-label="loading ? 'Evaluating...' : 'Evaluate readiness'"
      :submit-disabled="!studyInput.trim() || loading"
      :scope-guidance="scopeGuidance"
      :load-error="loadError"
      :idle-message="
        !loaded && !loading
          ? 'Select a study and country (and optionally a site) to evaluate startup greenlight gates.'
          : ''
      "
      @submit="loadReadiness(true)"
    >
      <template #before-site>
        <ClinicalInput
          id="greenlight-country"
          v-model="countryCode"
          as="select"
          label="Country"
          density="compact"
          :show-query-flag="false"
        >
          <option value="US">United States (US)</option>
          <option value="DE">Germany (DE)</option>
          <option value="GB">United Kingdom (GB)</option>
          <option value="JP">Japan (JP)</option>
          <option value="EU">European Union (EU)</option>
          <option value="GLOBAL">Global (GLOBAL)</option>
        </ClinicalInput>
      </template>
    </CtmsSectionScopeBar>

    <div
      v-if="singleGate"
      id="greenlight-site-card"
      class="gate-card"
      role="region"
      :aria-label="`Site ${singleGate.site_id} readiness`"
    >
      <div class="gate-header">
        <div>
          <strong>Site {{ singleGate.site_id }}</strong>
          <span class="meta-sep">·</span>
          <span>{{ singleGate.country_code }}</span>
        </div>
        <span
          class="gate-badge"
          :class="`gate-${singleGate.overall_status.toLowerCase()}`"
        >
          {{ formatClinicalStatus(singleGate.overall_status) }}
        </span>
      </div>

      <ul class="facet-list">
        <li
          v-for="facet in getGateFacets(singleGate)"
          :key="facet.facet_code"
          class="facet-row"
        >
          <span class="facet-name">{{ facet.display_name }}</span>
          <span class="facet-detail">{{ facet.evidence_summary }}</span>
          <span
            class="facet-status"
            :class="facet.is_satisfied ? 'facet-ok' : 'facet-blocked'"
          >
            {{ facet.is_satisfied ? "Satisfied" : "Blocking" }}
          </span>
        </li>
      </ul>

      <p
        v-if="singleGate.overall_status === 'NOT_EVALUATED'"
        id="greenlight-not-evaluated-note"
        class="readonly-note"
      >
        Not yet evaluated. Select Evaluate readiness to record the first
        evaluation.
      </p>

      <p v-if="singleGate.greenlight_certified_at" class="certified-meta">
        Certified by {{ singleGate.greenlight_certified_by }} on
        <ClinicalTimestamp :value="singleGate.greenlight_certified_at" />
      </p>

      <div
        v-if="
          singleGate.is_compliant &&
          singleGate.overall_status !== 'CERTIFIED' &&
          canCertify
        "
        class="certify-box"
      >
        <ClinicalInput
          id="greenlight-certify-reason"
          v-model="certifyReason"
          label="Part 11 certification rationale"
          type="text"
          placeholder="State clinical justification for certifying site greenlight"
          density="compact"
          :show-query-flag="false"
          extra-class="certify-input-field"
        />
        <button
          id="btn-certify-site-greenlight"
          type="button"
          class="btn btn-primary"
          :disabled="!certifyReason.trim() || certifying"
          @click="handleCertifyClick"
        >
          {{ certifying ? "Certifying..." : `Certify ${singleGate.site_id}` }}
        </button>
      </div>
      <p
        v-else-if="
          singleGate.is_compliant &&
          singleGate.overall_status !== 'CERTIFIED' &&
          !canCertify
        "
        id="greenlight-readonly-note"
        class="readonly-note"
      >
        Read-only view: startup greenlight certification requires Sponsor Data
        Management or System Administrator authorization.
      </p>
    </div>

    <div v-if="loaded" class="matrix-block">
      <h4 id="greenlight-matrix-heading" class="subsection-title">
        Country readiness matrix ({{ countryCode }})
      </h4>
      <p v-if="!countryMatrix.length" class="muted-status">
        No sites with milestones, monitoring visits, or delegation records were
        found in your assigned scope for
        {{
          singleGate?.study_id ||
          (isUuidLike(studyInput as string | undefined)
            ? "the selected study"
            : studyInput.trim())
        }}
        ({{ countryCode }}).
      </p>
      <template v-else>
        <CtmsGreenlightMatrixTable
          v-model:selected-sites="selectedMatrixSites"
          :columns="matrixColumns"
          :rows="countryMatrix"
        />

        <div
          v-if="canCertify && selectedMatrixSites.length"
          class="certify-box"
        >
          <ClinicalInput
            id="batch-certify-reason"
            v-model="batchReason"
            :label="`Batch certification rationale (${selectedMatrixSites.length} selected)`"
            type="text"
            placeholder="Part 11 justification for batch country certification"
            density="compact"
            :show-query-flag="false"
            extra-class="certify-input-field"
          />
          <button
            id="btn-batch-certify-greenlight"
            type="button"
            class="btn btn-primary"
            :disabled="!batchReason.trim() || certifying"
            @click="certifyBatch"
          >
            {{
              certifying
                ? "Certifying..."
                : `Batch certify (${selectedMatrixSites.length})`
            }}
          </button>
        </div>
      </template>
    </div>
    <ClinicalSignatureModal
      v-if="
        liveGreenlight.certifyModalOpen.value &&
        Boolean(liveGreenlight.certifyAttestation.value)
      "
      :is-open="liveGreenlight.certifyModalOpen.value"
      :attestation="liveGreenlight.certifyAttestation.value!"
      :username="signerUsername"
      :submitting="certifying"
      :error="liveGreenlight.certifyModalError.value"
      :teleport="false"
      @cancel="liveGreenlight.certifyModalOpen.value = false"
      @submit="submitAtlasGreenlightCert"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import {
  ClinicalInput,
  ClinicalTimestamp,
  type ClinicalSignatureSubmitPayload,
} from "ui/components";
import { handoffFocus } from "ui/composables";
import { ctmsApi, type SiteGreenlightGate } from "../../api/ctmsApi";
import { canCertifyGreenlight } from "../../canvas/authority";
import {
  scopedWorkspaceSectionProps,
  useScopedWorkspaceSection,
} from "../../composables/useScopedWorkspaceSection";
import { useLiveGreenlightController } from "../../composables/atlas/useLiveGreenlightController";
import { isUuidLike } from "../../utils/uuidScope";
import { formatClinicalStatus } from "../../utils/clinicalLabels";
import { defineLazyOverlay } from "../../utils/lazyOverlay";
import { LazyClinicalSignatureModal as ClinicalSignatureModal } from "../../composables/atlas/lazyLoaders";
import CtmsSectionScopeBar from "./CtmsSectionScopeBar.vue";
import "./ctmsWorkspaceSection.css";
const CtmsGreenlightMatrixTable = defineLazyOverlay(
  () => import("./CtmsGreenlightMatrixTable.vue")
);

const props = defineProps(scopedWorkspaceSectionProps);
const workspace = useScopedWorkspaceSection(props, {
  onStudyPropChange: () => void loadReadiness(),
  fallbackErrorTitle: "Startup readiness could not be loaded",
  fallbackErrorMessage: "Startup readiness could not be loaded.",
});
const { authStore, toasts, isStudyLocked, syncActiveScope, recordLoadFailure } =
  workspace;
const {
  assignedStudies,
  assignedSites,
  studyInput,
  siteInput,
  loading,
  loaded,
  loadError,
  scopeGuidance,
} = workspace;

const canCertify = computed(() => canCertifyGreenlight(authStore));
const matrixColumns = computed(() => {
  const cols = [
    {
      key: "site_id",
      label: "Site",
      rowHeader: true,
      sticky: "left",
      cardRole: "identifier",
      mono: true,
      sortable: true,
    },
    {
      key: "overall_status",
      label: "Status",
      cardRole: "status",
      sortable: true,
    },
    { key: "facets", label: "Satisfied facets" },
    { key: "reasons", label: "Blocking reasons", fullWidth: true },
    { key: "certified", label: "Certified" },
  ];
  return canCertify.value
    ? [{ key: "select", label: "Select", cardRole: "select" }, ...cols]
    : cols;
});
const countryCode = ref("US");
const singleGate = ref<SiteGreenlightGate | null>(null);
const countryMatrix = ref<SiteGreenlightGate[]>([]);
const selectedMatrixSites = ref<string[]>([]);
const certifyReason = ref("");
const batchReason = ref("");
const certifying = ref(false);
const signerUsername = computed(
  () =>
    authStore.identity?.username ||
    authStore.user?.username ||
    authStore.userId ||
    "sponsor_admin"
);
const signerDisplayName = computed(
  () =>
    `${authStore.identity?.firstName ?? ""} ${authStore.identity?.lastName ?? ""}`.trim() ||
    signerUsername.value
);
const tenantId = computed(() =>
  typeof authStore.identity?.tenantId === "string"
    ? authStore.identity.tenantId.trim()
    : ""
);
const liveGreenlight = useLiveGreenlightController({
  studyInput,
  siteInput,
  countryCode,
  singleGate: singleGate as unknown as import("vue").Ref<
    | import("../../composables/atlas/useLiveGreenlightController").GreenlightGateShape
    | null
  >,
  certifyReason,
  signerUsername,
  signerDisplayName,
  tenantId,
});

interface GateFacetSummary {
  facet_code: string;
  display_name: string;
  evidence_summary: string;
  is_satisfied: boolean;
}

function getGateFacets(gate: SiteGreenlightGate): GateFacetSummary[] {
  return [
    {
      facet_code: "REGULATORY_IRB",
      display_name: "IRB / EC Favorable Opinion",
      evidence_summary: gate.facet_regulatory_irb
        ? "Approved regulatory milestone on file"
        : "Pending IRB / EC approval",
      is_satisfied: Boolean(gate.facet_regulatory_irb),
    },
    {
      facet_code: "CTA_BUDGET",
      display_name: "CTA & Budget Executed",
      evidence_summary: gate.facet_cta_budget
        ? "Executed clinical trial agreement verified"
        : "Pending CTA / budget execution",
      is_satisfied: Boolean(gate.facet_cta_budget),
    },
    {
      facet_code: "EISF_BASELINE",
      display_name: "eISF Baseline Complete",
      evidence_summary: gate.facet_eisf_baseline
        ? "Essential investigator site file complete"
        : "Missing baseline eISF artifacts",
      is_satisfied: Boolean(gate.facet_eisf_baseline),
    },
    {
      facet_code: "DOA_LOG",
      display_name: "PI Delegation Log Signed",
      evidence_summary: gate.facet_doa_log
        ? "PI-endorsed DoA log active"
        : "Pending PI delegation sign-off",
      is_satisfied: Boolean(gate.facet_doa_log),
    },
    {
      facet_code: "STAFF_TRAINING",
      display_name: "GCP & Protocol Training",
      evidence_summary: gate.facet_staff_training
        ? "Delegated staff training verified"
        : "Incomplete staff training records",
      is_satisfied: Boolean(gate.facet_staff_training),
    },
    {
      facet_code: "IP_RELEASE",
      display_name: "Investigational Supply Released",
      evidence_summary: gate.facet_ip_release
        ? "Site supply authorization active"
        : "Investigational product hold",
      is_satisfied: Boolean(gate.facet_ip_release),
    },
  ];
}

/**
 * Loads startup readiness. `explicitEvaluate` is true only for the user's Evaluate readiness action, the one path allowed
 * to write a first Atlas greenlight evaluation; page loads and scope changes only read.
 */
async function loadReadiness(explicitEvaluate = false) {
  const study = studyInput.value.trim();
  const site = siteInput.value.trim();
  if (!study) return;

  syncActiveScope(study, site);
  loading.value = true;
  loadError.value = "";
  scopeGuidance.value = "";
  selectedMatrixSites.value = [];

  try {
    if (liveGreenlight.isLiveAtlasScope.value) {
      const liveResult = await liveGreenlight.loadLiveGreenlight(study, site, {
        evaluateIfMissing: explicitEvaluate,
      });
      if (liveResult.guidance || !liveResult.gate) {
        singleGate.value = null;
        countryMatrix.value = [];
        loaded.value = false;
        scopeGuidance.value = liveResult.guidance;
        return;
      }
      const gate = liveResult.gate as unknown as SiteGreenlightGate;
      singleGate.value = gate;
      countryMatrix.value = [gate];
      loaded.value = true;
      return;
    }
    const [matrix, gate] = await Promise.all([
      ctmsApi.getCountryGreenlightMatrix(study, countryCode.value),
      site
        ? ctmsApi.evaluateSiteGreenlight(site, study, countryCode.value)
        : Promise.resolve(null),
    ]);
    countryMatrix.value = matrix || [];
    singleGate.value = gate;
    loaded.value = true;
  } catch (err) {
    singleGate.value = null;
    countryMatrix.value = [];
    recordLoadFailure(err, study, site);
  } finally {
    loading.value = false;
  }
}

function handleCertifyClick() {
  if (!singleGate.value || !certifyReason.value.trim() || !canCertify.value)
    return;
  if (liveGreenlight.isLiveAtlasScope.value) {
    liveGreenlight.certifyModalError.value = "";
    liveGreenlight.certifyModalOpen.value = true;
    return;
  }
  void certifySingleSite();
}

async function submitAtlasGreenlightCert(
  payload: ClinicalSignatureSubmitPayload
) {
  certifying.value = true;
  liveGreenlight.certifyModalError.value = "";
  try {
    const gate = (await liveGreenlight.certifyLiveGreenlight(
      payload
    )) as unknown as SiteGreenlightGate;
    singleGate.value = gate;
    countryMatrix.value = [gate];
    certifyReason.value = "";
    liveGreenlight.certifyModalOpen.value = false;
    toasts.push({
      tone: "success",
      title: `Site ${gate.site_id} certified`,
      message: "21 CFR Part 11 greenlight certification recorded.",
    });
    void handoffFocus("#ctms-greenlight-title");
  } catch (err) {
    liveGreenlight.certifyModalError.value =
      err instanceof Error ? err.message : "Site certification failed.";
    toasts.apiError("Site certification failed", err);
  } finally {
    certifying.value = false;
  }
}

async function certifySingleSite() {
  if (!singleGate.value || !certifyReason.value.trim() || !canCertify.value) {
    return;
  }
  certifying.value = true;
  try {
    const updated = await ctmsApi.certifySiteGreenlight(
      singleGate.value.site_id,
      singleGate.value.study_id,
      certifyReason.value.trim(),
      singleGate.value.country_code
    );
    singleGate.value = updated;
    certifyReason.value = "";
    toasts.push({
      tone: "success",
      title: `Site ${updated.site_id} certified`,
      message: "Startup greenlight certification recorded.",
    });
    await loadReadiness();
    void handoffFocus("#ctms-greenlight-title");
  } catch (err) {
    toasts.apiError("Site certification failed", err);
  } finally {
    certifying.value = false;
  }
}

async function certifyBatch() {
  const study = studyInput.value.trim();
  if (
    !study ||
    !selectedMatrixSites.value.length ||
    !batchReason.value.trim() ||
    !canCertify.value
  ) {
    return;
  }
  certifying.value = true;
  try {
    const res = await ctmsApi.batchCertifyCountrySites(
      {
        study_id: study,
        country_code: countryCode.value,
        site_ids: selectedMatrixSites.value,
        meaning: batchReason.value.trim(),
      },
      batchReason.value.trim()
    );
    batchReason.value = "";
    selectedMatrixSites.value = [];
    toasts.push({
      tone: "success",
      title: `Certified ${res.certified_count} site(s)`,
      message: `Country ${res.country_code} startup greenlight updated.`,
    });
    await loadReadiness();
    void handoffFocus("#ctms-greenlight-title");
  } catch (err) {
    toasts.apiError("Batch certification failed", err);
  } finally {
    certifying.value = false;
  }
}

onMounted(() => {
  if (studyInput.value.trim()) {
    void loadReadiness();
  }
});
</script>

<style scoped src="./ctmsGreenlightSection.css"></style>
