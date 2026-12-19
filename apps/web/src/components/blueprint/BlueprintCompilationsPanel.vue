<template>
  <section
    id="blueprint-compilations-panel"
    class="blueprint-live-panel"
    aria-labelledby="blueprint-compilations-title"
  >
    <ClinicalGovernanceBanner
      id="blueprint-compilations-banner"
      :status="bannerStatus"
      :status-label="bannerLabel"
      :summary="bannerSummary"
      aria-label="Blueprint compilation governance status"
    >
      <template #actions>
        <ClinicalGatedAction
          :permitted="canCompile"
          :reason="compileGateReason"
        >
          <template #default="{ disabled }">
            <button
              id="btn-open-blueprint-compile"
              type="button"
              class="btn blueprint-primary-btn"
              :disabled="disabled || compileMutation.isPending.value"
              @click="compileDrawerOpen = true"
            >
              Compile protocol snapshot
            </button>
          </template>
        </ClinicalGatedAction>
      </template>
    </ClinicalGovernanceBanner>

    <div class="blueprint-panel-header">
      <div>
        <h2 id="blueprint-compilations-title" class="blueprint-panel-title">
          Persisted Blueprint Compilations
        </h2>
        <p class="blueprint-panel-subtitle">
          USDM protocol compilation snapshots persisted in Cadence Blueprint ({{
            timezoneLabel
          }}).
        </p>
      </div>
      <ClinicalInput
        id="blueprint-compilation-version-filter"
        v-model="versionFilter"
        label="Protocol version"
        placeholder="All versions (e.g. 1.0)"
        density="compact"
        :show-query-flag="false"
      />
    </div>

    <p
      v-if="compilationsQuery.isError.value"
      id="blueprint-compilations-error"
      class="blueprint-error-note"
      role="alert"
    >
      {{
        compilationsQuery.error.value?.message ||
        "Unable to load persisted Blueprint compilations."
      }}
    </p>
    <p v-else-if="!resolvedStudyKey" class="blueprint-muted-note" role="status">
      Select a clinical study with a resolved study key to inspect or trigger
      persisted Blueprint compilations.
    </p>
    <p
      v-else-if="compilationsQuery.isPending.value"
      class="blueprint-muted-note"
      role="status"
    >
      Loading persisted protocol compilations...
    </p>
    <p
      v-else-if="!compilations.length"
      class="blueprint-muted-note"
      role="status"
    >
      No persisted Blueprint compilations recorded for this study yet.
    </p>
    <ClinicalDataTable
      v-else
      hide-header
      plain
      labelled-by="blueprint-compilations-title"
      table-id="blueprint-compilations-table"
      table-class="data-table blueprint-tabular-table"
      :columns="columns"
      :data="compilations"
      row-key="artifact_id"
    >
      <template #cell-protocol_version="{ row }">
        <strong class="tabular-num">v{{ row.protocol_version }}</strong>
      </template>
      <template #cell-build_fingerprint="{ row }">
        <code class="mono-digest">{{
          shortDigest(row.build_fingerprint)
        }}</code>
      </template>
      <template #cell-schedule_of_activities_count="{ row }">
        <span class="tabular-num">{{ row.schedule_of_activities_count }}</span>
      </template>
      <template #cell-edit_check_count="{ row }">
        <span class="tabular-num">{{ row.edit_check_count }}</span>
      </template>
      <template #cell-compiled_at_utc="{ row }">
        <ClinicalTimestamp
          :value="row.compiled_at_utc"
          :timezone="timezoneLabel"
        />
      </template>
    </ClinicalDataTable>

    <BlueprintCompileDrawer
      :is-open="compileDrawerOpen"
      :pending="compileMutation.isPending.value"
      :error-message="compileError"
      :initial-version="protocolVersion"
      :default-activities="defaultActivities"
      :default-edit-checks="defaultEditChecks"
      @close="compileDrawerOpen = false"
      @submit="submitCompilation"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalGatedAction,
  ClinicalGovernanceBanner,
  ClinicalInput,
  ClinicalTimestamp,
} from "ui/components";
import { resolveDisplayTimeZone } from "ui/clinical";
import {
  useBlueprintCompilationsQuery,
  useCompileProtocolMutation,
  type BlueprintCompilationArtifact,
} from "../../composables/useBlueprintQueries";
import { useAuthStore } from "../../stores/auth";
import { useToastStore } from "../../stores/toasts.js";
import { isUuidLike } from "../../utils/uuidScope";
import BlueprintCompileDrawer from "./BlueprintCompileDrawer.vue";
import "./productGovernancePanel.css";

const props = defineProps<{
  studyKey?: string | null;
  protocolVersion?: string | null;
  usdmCanonicalJson?: string | null;
  defaultActivities?: string[];
  defaultEditChecks?: string[];
}>();

const authStore = useAuthStore();
const toasts = useToastStore();
const timezoneLabel = resolveDisplayTimeZone();

const resolvedStudyKey = computed<string | null>(() => {
  const raw = props.studyKey?.trim() ?? "";
  return isUuidLike(raw) ? raw : null;
});
const tenantKey = computed<string>(() => {
  const raw = authStore.identity?.tenantId;
  return typeof raw === "string" ? raw.trim() : "";
});

const versionFilter = ref(props.protocolVersion?.trim() ?? "");
const filterVersionRef = computed<string | null>(() =>
  versionFilter.value.trim() ? versionFilter.value.trim() : null
);
const compilationsQuery = useBlueprintCompilationsQuery(
  resolvedStudyKey,
  filterVersionRef
);
const compileMutation = useCompileProtocolMutation();
const compilations = computed<BlueprintCompilationArtifact[]>(
  () => compilationsQuery.data.value ?? []
);

const canCompile = computed<boolean>(() =>
  Boolean(resolvedStudyKey.value && tenantKey.value)
);
const compileGateReason = computed<string>(() =>
  canCompile.value
    ? ""
    : "An active study key and tenant context are required to persist a Blueprint compilation."
);

const bannerStatus = computed<"loading" | "ready" | "blocked">(() => {
  if (compilationsQuery.isPending.value && resolvedStudyKey.value) {
    return "loading";
  }
  return resolvedStudyKey.value ? "ready" : "blocked";
});
const bannerLabel = computed<string>(() => {
  if (!resolvedStudyKey.value) return "Scope Required";
  return compilations.value.length
    ? `${compilations.value.length} Compiled Snapshot(s)`
    : "Ready to Compile";
});
const bannerSummary = computed<string>(() => {
  if (!resolvedStudyKey.value) {
    return "Open a study with a canonical study key to persist Blueprint compilations.";
  }
  const latest = compilations.value[0];
  return latest
    ? `Latest build v${latest.protocol_version} (${latest.schedule_of_activities_count} SoA activities, ${latest.edit_check_count} edit checks).`
    : "No persisted Blueprint compilation snapshots recorded yet.";
});

const columns = [
  { key: "protocol_version", label: "Version", rowHeader: true },
  { key: "build_fingerprint", label: "Build Fingerprint" },
  {
    key: "schedule_of_activities_count",
    label: "SoA Activities",
    align: "right",
  },
  { key: "edit_check_count", label: "Edit Checks", align: "right" },
  { key: "compiled_at_utc", label: `Compiled (${timezoneLabel})` },
];

const compileDrawerOpen = ref(false);
const compileError = ref("");

function shortDigest(hash?: string | null): string {
  if (!hash) return "—";
  return hash.length > 12 ? `${hash.slice(0, 12)}…` : hash;
}

async function submitCompilation(payload: {
  protocolVersion: string;
  scheduleOfActivities: string[];
  editCheckRuleIds: string[];
  reasonForChange: string;
}) {
  if (!resolvedStudyKey.value || !tenantKey.value) return;
  compileError.value = "";
  try {
    const artifact = await compileMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: resolvedStudyKey.value,
      protocolVersion: payload.protocolVersion,
      usdmCanonicalJson:
        props.usdmCanonicalJson?.trim() ||
        JSON.stringify({
          usdmVersion: "4.0",
          protocolVersion: payload.protocolVersion,
        }),
      scheduleOfActivities: payload.scheduleOfActivities,
      editCheckRuleIds: payload.editCheckRuleIds,
      reasonForChange: payload.reasonForChange,
      payloadFormat: "usdm-json",
    });
    compileDrawerOpen.value = false;
    toasts.push({
      tone: "success",
      title: `Compiled Blueprint v${artifact.protocol_version}`,
      message: `${artifact.schedule_of_activities_count} SoA activities and ${artifact.edit_check_count} edit checks persisted.`,
    });
  } catch (err) {
    compileError.value =
      err instanceof Error ? err.message : "Blueprint compilation failed.";
    toasts.apiError("Blueprint compilation failed", err);
  }
}
</script>
