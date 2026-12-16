import { computed, type Ref } from "vue";
import { QueryClient, useMutation, useQuery } from "@tanstack/vue-query";
import {
  auditorService,
  type AssembleInspectionBinderInput,
  type AuditLogParams,
  type CoreSignatureReceiptQueryParams,
  type CoreSignatureReceiptsPage,
  type CoreSignatureReceiptVerification,
  type ExecutionIntegrityResult,
  type InspectionBinderListPage,
  type InspectionBinderSummary,
  type InspectionBinderVerificationResult,
  type KernelAuditEvidencePage,
} from "../api/auditor";
import {
  registerLogoutCleanup,
  registerSessionCacheClearHandler,
} from "../auth/sessionCoordinator.js";

export type {
  AssembleInspectionBinderInput,
  AttributedAuditEntry,
  AuditLogParams,
  CoreSignatureReceipt,
  CoreSignatureReceiptQueryParams,
  CoreSignatureReceiptsPage,
  CoreSignatureReceiptVerification,
  ExecutionIntegrityResult,
  InspectionBinderListPage,
  InspectionBinderSummary,
  InspectionBinderVerificationResult,
  KernelAuditEvidenceEntry,
  KernelAuditEvidencePage,
  SchemaAuditVerificationResult,
} from "../api/auditor";

export {
  ATTRIBUTED_AUDIT_EXPORT_HEADERS,
  AUDITOR_STUDY_OPTIONS,
  buildAttributedAuditExportRecords,
  correlateAuditEntriesWithReceipts,
  downloadAttributedAuditExport,
  fetchAttributedAuditExportEntries,
  serializeAttributedAuditExport,
} from "./auditorExport";

export function downloadInspectionBinderFile(
  binderId: string,
  binderCode?: string
) {
  return auditorService.downloadInspectionBinder(binderId, binderCode);
}

export const AUDITOR_QUERY_KEY_PREFIX = "auditor";

export const auditorQueryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 15_000,
      gcTime: 120_000,
      retry: false,
      refetchOnWindowFocus: false,
    },
  },
});

export function clearAuditorQueryCache(): void {
  auditorQueryClient.removeQueries({
    queryKey: [AUDITOR_QUERY_KEY_PREFIX],
  });
  auditorQueryClient.clear();
}

registerLogoutCleanup(clearAuditorQueryCache);
registerSessionCacheClearHandler(() => {
  clearAuditorQueryCache();
});

export function useAuditIntegrityQuery() {
  return useQuery<ExecutionIntegrityResult>(
    {
      queryKey: [AUDITOR_QUERY_KEY_PREFIX, "integrity"],
      queryFn: () => auditorService.getExecutionIntegrity(),
    },
    auditorQueryClient
  );
}

export function useKernelAuditEvidenceQuery(params: Ref<AuditLogParams>) {
  return useQuery<KernelAuditEvidencePage>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "kernel-evidence-audit",
        params.value,
      ]),
      queryFn: () => auditorService.getKernelAuditEvidence(params.value),
    },
    auditorQueryClient
  );
}

export function useCoreSignatureReceiptsQuery(
  params: Ref<CoreSignatureReceiptQueryParams>
) {
  return useQuery<CoreSignatureReceiptsPage>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "signature-receipts",
        params.value,
      ]),
      queryFn: () => auditorService.listSignatureReceipts(params.value),
    },
    auditorQueryClient
  );
}

export function useVerifySignatureReceiptQuery(
  signatureId: Ref<string | null>
) {
  return useQuery<CoreSignatureReceiptVerification>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "signature-receipt-verify",
        signatureId.value,
      ]),
      enabled: computed(() => Boolean(signatureId.value)),
      queryFn: () => {
        if (!signatureId.value) {
          throw new Error("Signature ID is required for verification.");
        }
        return auditorService.verifySignatureReceipt(signatureId.value);
      },
      staleTime: 0,
    },
    auditorQueryClient
  );
}

export function useInspectionBindersQuery(studyKey: Ref<string | undefined>) {
  return useQuery<InspectionBinderListPage>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "inspection-binders",
        studyKey.value ?? "all",
      ]),
      queryFn: () => auditorService.listInspectionBinders(studyKey.value),
    },
    auditorQueryClient
  );
}

export function useVerifyInspectionBinderQuery(binderId: Ref<string | null>) {
  return useQuery<InspectionBinderVerificationResult>(
    {
      queryKey: computed(() => [
        AUDITOR_QUERY_KEY_PREFIX,
        "inspection-binder-verify",
        binderId.value,
      ]),
      enabled: computed(() => Boolean(binderId.value)),
      queryFn: () => {
        if (!binderId.value) {
          throw new Error("Binder ID is required for verification.");
        }
        return auditorService.verifyInspectionBinder(binderId.value);
      },
      staleTime: 0,
    },
    auditorQueryClient
  );
}

export function useAssembleInspectionBinderMutation() {
  return useMutation<
    InspectionBinderSummary,
    Error,
    AssembleInspectionBinderInput
  >(
    {
      mutationFn: (input) => auditorService.assembleInspectionBinder(input),
      onSuccess: () => {
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "inspection-binders"],
        });
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "integrity"],
        });
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "signature-receipts"],
        });
        auditorQueryClient.invalidateQueries({
          queryKey: [AUDITOR_QUERY_KEY_PREFIX, "kernel-evidence-audit"],
        });
      },
    },
    auditorQueryClient
  );
}
