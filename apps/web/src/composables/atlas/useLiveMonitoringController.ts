import { computed, type Ref } from "vue";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasApi,
  atlasQueryClient,
  useFileMonitoringReportMutation,
  useScheduleMonitoringVisitMutation,
  type MonitoringVisitSummary,
} from "../useAtlasQueries";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";

export interface MappedMonitoringVisitRow {
  id: string;
  study_id: string;
  site_id: string;
  cra_id: string;
  visit_type: string;
  scheduled_date: string;
  actual_date: string | null;
  status: string;
  findings: Array<{
    text: string;
    severity: string;
    resolution_status: string;
  }>;
}

export function useLiveMonitoringController(options: {
  studyInput: Ref<string>;
  siteInput: Ref<string>;
  tenantId: Ref<string>;
}) {
  const scheduleMutation = useScheduleMonitoringVisitMutation();
  const fileReportMutation = useFileMonitoringReportMutation();

  const isLiveAtlasMonitoringScope = computed(
    () => !isDemoBuild() && isUuidLike(options.studyInput.value.trim())
  );

  function mapVisit(visit: MonitoringVisitSummary): MappedMonitoringVisitRow {
    return {
      id: visit.visit_id,
      study_id: String(visit.study_key ?? options.studyInput.value.trim()),
      site_id: String(visit.site_key ?? options.siteInput.value.trim()),
      cra_id: visit.monitor_actor_id,
      visit_type: visit.visit_type,
      scheduled_date: visit.scheduled_date_utc,
      actual_date: visit.completed_at_utc,
      status: visit.status,
      findings: (visit.findings ?? []).map((text) => ({
        text,
        severity: "MINOR",
        resolution_status: "OPEN",
      })),
    };
  }

  async function loadLiveVisits(
    study: string,
    site: string
  ): Promise<MappedMonitoringVisitRow[]> {
    const siteKey = isUuidLike(site) ? site : undefined;
    const atlasVisits = await atlasQueryClient.fetchQuery({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "monitoring", study, siteKey ?? ""],
      queryFn: () => atlasApi.listMonitoringVisits(study, siteKey),
    });
    return atlasVisits.map(mapVisit);
  }

  async function scheduleLiveVisit(input: {
    study: string;
    site: string;
    visitType: string;
    monitorActorId: string;
    scheduledDateUtc: string;
    reasonForChange: string;
  }) {
    return scheduleMutation.mutateAsync({
      tenantKey: options.tenantId.value || input.study,
      studyKey: input.study,
      siteKey: input.site,
      visitType: input.visitType,
      monitorActorId: input.monitorActorId,
      scheduledDateUtc: input.scheduledDateUtc,
      findings: [],
      reasonForChange: input.reasonForChange,
    });
  }

  async function fileLiveReport(input: {
    visitId: string;
    findings: Array<{ severity: string; text: string }>;
    reasonForChange: string;
  }) {
    return fileReportMutation.mutateAsync({
      visitId: input.visitId,
      studyKey: options.studyInput.value.trim(),
      findings: input.findings.map((f) => `${f.severity}: ${f.text}`),
      reasonForChange: input.reasonForChange,
    });
  }

  return {
    isLiveAtlasMonitoringScope,
    isUuidLike,
    loadLiveVisits,
    scheduleLiveVisit,
    fileLiveReport,
  };
}
