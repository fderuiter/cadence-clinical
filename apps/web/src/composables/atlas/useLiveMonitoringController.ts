import { computed, ref, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { useAuthStore } from "../../stores/auth.js";
import { useToastStore } from "../../stores/toasts.js";
import { isDemoBuild } from "../../utils/demoMode";
import { loadAttestation } from "./lazyLoaders";
import { loadLiveAtlasActions } from "./liveAtlasLoader";
import {
  normalizeAtlasMonitoringStatus,
  type MappedMonitoringVisitRow,
  type PendingAtlasMonitoringReport,
} from "./liveAtlasMappers";

export {
  normalizeAtlasMonitoringStatus,
  type MappedMonitoringVisitRow,
  type PendingAtlasMonitoringReport,
};

export function useLiveMonitoringController(options: {
  studyInput: Ref<string>;
  siteInput: Ref<string>;
  tenantId: Ref<string>;
  saving?: Ref<boolean>;
  onReportFiled?: (completed: PendingAtlasMonitoringReport) => Promise<void>;
}) {
  const authStore = useAuthStore();
  const toasts = useToastStore();
  const isLiveAtlasMonitoringScope = computed(() => !isDemoBuild());
  const signerUsername = computed(
    () =>
      authStore.identity?.username ||
      authStore.user?.username ||
      authStore.userId ||
      "cra_monitor"
  );
  const signerDisplayName = computed(
    () =>
      `${authStore.identity?.firstName ?? ""} ${authStore.identity?.lastName ?? ""}`.trim() ||
      signerUsername.value
  );

  const pendingAtlasReport = ref<PendingAtlasMonitoringReport | null>(null);
  const atlasReportModalError = ref("");
  const atlasReportAttestation = ref<Part11AttestationContext | null>(null);

  type ActionsMod = NonNullable<
    Awaited<ReturnType<typeof loadLiveAtlasActions>>
  >;
  type ScopeResolver = ReturnType<ActionsMod["useAtlasScopeResolver"]>;
  let cachedResolver: ScopeResolver | null = null;

  async function getActions() {
    const actions = await loadLiveAtlasActions();
    if (!actions) return null;
    cachedResolver ??= actions.useAtlasScopeResolver();
    return { actions, resolver: cachedResolver };
  }

  async function loadLiveVisits(study: string, site: string) {
    const ctx = await getActions();
    if (!ctx) return { visits: [] as MappedMonitoringVisitRow[], guidance: "" };
    return ctx.actions.runLiveMonitoringLoad(ctx.resolver, study, site);
  }

  async function scheduleLiveVisit(input: {
    study: string;
    site: string;
    visitType: string;
    monitorActorId: string;
    scheduledDateUtc: string;
    reasonForChange: string;
  }) {
    const ctx = await getActions();
    if (!ctx) throw new Error("Atlas monitoring unavailable in demo mode.");
    return ctx.actions.runLiveMonitoringSchedule(ctx.resolver, {
      ...input,
      tenantId: options.tenantId.value,
    });
  }

  function queueLiveReport(pending: PendingAtlasMonitoringReport) {
    atlasReportModalError.value = "";
    atlasReportAttestation.value = null;
    pendingAtlasReport.value = pending;
    void loadAttestation().then((mod) => {
      if (!mod || !pendingAtlasReport.value) return;
      atlasReportAttestation.value = mod.buildWorkspaceAttestation({
        username: signerUsername.value,
        signerName: signerDisplayName.value,
        verifiedRole: "CRA Monitor",
        recordTitle: `File ${pending.visitType} monitoring visit report for ${pending.siteDisplayCode}`,
        recordType: "Atlas Monitoring Visit Report",
        recordVersion:
          typeof pending.expectedVersionIndex === "number"
            ? `v${pending.expectedVersionIndex}`
            : "v1.0",
        recordScope: pending.siteDisplayCode,
        reasons: ["Monitoring Visit Report Filing"],
      });
    });
  }

  function cancelLiveReport() {
    pendingAtlasReport.value = null;
    atlasReportModalError.value = "";
    atlasReportAttestation.value = null;
  }

  async function submitAtlasReportSignature(
    payload: ClinicalSignatureSubmitPayload
  ) {
    const pending = pendingAtlasReport.value;
    if (!pending) return;
    if (options.saving) options.saving.value = true;
    atlasReportModalError.value = "";
    try {
      const ctx = await getActions();
      if (!ctx) throw new Error("Atlas monitoring unavailable in demo mode.");
      await ctx.actions.runLiveMonitoringReportFiling(ctx.resolver, {
        payload,
        studyInput: options.studyInput.value,
        visitId: pending.visitId,
        findings: pending.findings,
        reasonForChange: pending.reasonForChange,
        expectedVersionIndex: pending.expectedVersionIndex,
      });
      pendingAtlasReport.value = null;
      atlasReportAttestation.value = null;
      toasts.push({
        tone: "success",
        title: "Monitoring visit completed",
        message: `${pending.visitType} report signed and filed for ${pending.siteDisplayCode}.`,
      });
      if (options.onReportFiled) await options.onReportFiled(pending);
    } catch (err) {
      atlasReportModalError.value =
        err instanceof Error
          ? err.message
          : "Monitoring visit report could not be filed.";
      toasts.apiError("Visit could not be completed", err);
    } finally {
      if (options.saving) options.saving.value = false;
    }
  }

  return {
    isLiveAtlasMonitoringScope,
    signerUsername,
    pendingAtlasReport,
    atlasReportModalError,
    atlasReportAttestation,
    loadLiveVisits,
    scheduleLiveVisit,
    queueLiveReport,
    cancelLiveReport,
    submitAtlasReportSignature,
  };
}
