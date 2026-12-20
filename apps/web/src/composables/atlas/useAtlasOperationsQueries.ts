import { computed, type Ref } from "vue";
import { useMutation, useQuery } from "@tanstack/vue-query";
import {
  atlasApi,
  type AtlasEtmfCompletenessBatchWebhookInput,
  type AtlasEtmfCompletenessWebhookInput,
  type AtlasFilingCompletenessReport,
  type AtlasOperationEnvelopeResponse,
  type EssentialDocumentDescriptor,
  type EssentialDocumentSignatureEvidence,
  type FileAtlasEssentialDocumentInput,
  type FileAtlasMonitoringReportInput,
  type MonitoringVisitSummary,
  type ScheduleAtlasMonitoringVisitInput,
} from "../../api/atlasApi";
import { ATLAS_QUERY_KEY_PREFIX, atlasQueryClient } from "./queryClient";

export function useAtlasMonitoringVisitsQuery(
  studyKey: Ref<string | null>,
  siteKey?: Ref<string | null>
) {
  return useQuery<MonitoringVisitSummary[]>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "monitoring",
        studyKey.value ?? "",
        siteKey?.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value?.trim())),
      queryFn: () => {
        if (!studyKey.value?.trim()) {
          throw new Error(
            "Study key is required to load Atlas monitoring visits."
          );
        }
        return atlasApi.listMonitoringVisits(
          studyKey.value,
          siteKey?.value || undefined
        );
      },
    },
    atlasQueryClient
  );
}

export function useScheduleMonitoringVisitMutation() {
  return useMutation<
    MonitoringVisitSummary,
    Error,
    ScheduleAtlasMonitoringVisitInput
  >(
    {
      mutationFn: (input) => atlasApi.scheduleMonitoringVisit(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [
            ATLAS_QUERY_KEY_PREFIX,
            "monitoring",
            variables.studyKey.trim(),
          ],
        });
      },
    },
    atlasQueryClient
  );
}

export function useFileMonitoringReportMutation() {
  return useMutation<
    MonitoringVisitSummary,
    Error,
    FileAtlasMonitoringReportInput
  >(
    {
      mutationFn: (input) => atlasApi.fileMonitoringReport(input),
      onSuccess: (_data, variables) => {
        void atlasQueryClient.invalidateQueries({
          queryKey: variables.studyKey?.trim()
            ? [ATLAS_QUERY_KEY_PREFIX, "monitoring", variables.studyKey.trim()]
            : [ATLAS_QUERY_KEY_PREFIX, "monitoring"],
        });
      },
    },
    atlasQueryClient
  );
}

export function useAtlasDocumentsQuery(
  studyKey: Ref<string | null>,
  siteKey?: Ref<string | null>
) {
  return useQuery<EssentialDocumentDescriptor[]>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "documents",
        studyKey.value ?? "",
        siteKey?.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value?.trim())),
      queryFn: () => {
        if (!studyKey.value?.trim()) {
          throw new Error(
            "Study key is required to load Atlas essential documents."
          );
        }
        return atlasApi.listEssentialDocuments(
          studyKey.value,
          siteKey?.value || undefined
        );
      },
    },
    atlasQueryClient
  );
}

export function useAtlasDocumentDetailQuery(documentId: Ref<string | null>) {
  return useQuery<EssentialDocumentDescriptor>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "document-detail",
        documentId.value ?? "",
      ]),
      enabled: computed(() => Boolean(documentId.value?.trim())),
      queryFn: () => {
        if (!documentId.value?.trim()) {
          throw new Error(
            "Document ID is required to load Atlas document detail."
          );
        }
        return atlasApi.getEssentialDocument(documentId.value);
      },
    },
    atlasQueryClient
  );
}

export function useAtlasDocumentCompletenessQuery(
  studyKey: Ref<string | null>,
  siteKey?: Ref<string | null>,
  expectedArtifactCodes?: Ref<string[] | undefined>,
  cutoffUtc?: Ref<string | null>
) {
  return useQuery<AtlasFilingCompletenessReport>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "completeness",
        studyKey.value ?? "",
        siteKey?.value ?? "",
        (expectedArtifactCodes?.value ?? []).join(","),
        cutoffUtc?.value ?? "",
      ]),
      enabled: computed(() => Boolean(studyKey.value?.trim())),
      queryFn: () => {
        if (!studyKey.value?.trim()) {
          throw new Error(
            "Study key is required to evaluate Atlas filing completeness."
          );
        }
        return atlasApi.getDocumentCompleteness(studyKey.value, {
          siteKey: siteKey?.value || undefined,
          expectedArtifactCodes: expectedArtifactCodes?.value,
          cutoffUtc: cutoffUtc?.value || undefined,
        });
      },
    },
    atlasQueryClient
  );
}

export function useAtlasDocumentSignatureEvidenceQuery(
  documentId: Ref<string | null>
) {
  return useQuery<EssentialDocumentSignatureEvidence>(
    {
      queryKey: computed(() => [
        ATLAS_QUERY_KEY_PREFIX,
        "signature-evidence",
        documentId.value ?? "",
      ]),
      enabled: computed(() => Boolean(documentId.value?.trim())),
      queryFn: () => {
        if (!documentId.value?.trim()) {
          throw new Error(
            "Document ID is required to inspect Atlas signature evidence."
          );
        }
        return atlasApi.getDocumentSignatureEvidence(documentId.value);
      },
    },
    atlasQueryClient
  );
}

export function useFileEssentialDocumentMutation() {
  return useMutation<
    EssentialDocumentDescriptor,
    Error,
    FileAtlasEssentialDocumentInput
  >(
    {
      mutationFn: (input) => atlasApi.fileEssentialDocument(input),
      onSuccess: (data, variables) => {
        const study = variables.studyKey.trim();
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "documents", study],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "completeness", study],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "signature-evidence"],
        });
        if (data?.document_id) {
          void atlasQueryClient.invalidateQueries({
            queryKey: [
              ATLAS_QUERY_KEY_PREFIX,
              "document-detail",
              data.document_id,
            ],
          });
        }
      },
    },
    atlasQueryClient
  );
}

export function usePostEtmfCompletenessWebhookMutation() {
  return useMutation<
    AtlasOperationEnvelopeResponse,
    Error,
    AtlasEtmfCompletenessWebhookInput
  >(
    {
      mutationFn: (input) => atlasApi.postEtmfCompletenessWebhook(input),
      onSuccess: () => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "completeness"],
        });
      },
    },
    atlasQueryClient
  );
}

export function usePostEtmfCompletenessBatchWebhookMutation() {
  return useMutation<
    AtlasOperationEnvelopeResponse,
    Error,
    AtlasEtmfCompletenessBatchWebhookInput
  >(
    {
      mutationFn: (input) => atlasApi.postEtmfCompletenessBatchWebhook(input),
      onSuccess: () => {
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance"],
        });
        void atlasQueryClient.invalidateQueries({
          queryKey: [ATLAS_QUERY_KEY_PREFIX, "completeness"],
        });
      },
    },
    atlasQueryClient
  );
}
