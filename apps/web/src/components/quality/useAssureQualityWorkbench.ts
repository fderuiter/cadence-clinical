import { computed, ref } from "vue";
import {
  useAssembleInspectionBinderMutation,
  useAssureCapasQuery,
  useAssureCtqFactorsQuery,
  useCloseAssureCapaMutation,
  useEvaluateLockReadinessMutation,
  useLockStudyMutation,
  useOpenAssureCapaMutation,
  useRegisterCtqFactorMutation,
  type AssureCapaSummary,
  type InspectionBinderSummary,
  type LockReadinessSnapshot,
  type OpenAssureCapaInput,
  type RegisterCtqFactorInput,
  type StudyLockEnforcementResult,
} from "../../composables/useAssureQualityQueries";
import { useAssureReleaseDispositionsQuery } from "../../composables/useAssureDispositionQueries";
import { useAssureQualityScope } from "./useAssureQualityScope";

export function useAssureQualityWorkbench() {
  const scope = useAssureQualityScope();
  const { studyKey, studyDisplayLabel, tenantKey, signerDisplayName } = scope;
  const ctqQuery = useAssureCtqFactorsQuery(studyKey);
  const capasQuery = useAssureCapasQuery(studyKey);
  const dispositionsQuery = useAssureReleaseDispositionsQuery(
    studyKey,
    scope.canReadDisposition
  );

  const registerCtqMutation = useRegisterCtqFactorMutation();
  const openCapaMutation = useOpenAssureCapaMutation();
  const closeCapaMutation = useCloseAssureCapaMutation();
  const evalReadinessMutation = useEvaluateLockReadinessMutation();
  const lockStudyMutation = useLockStudyMutation();
  const binderMutation = useAssembleInspectionBinderMutation();

  const ctqFactors = computed(() => ctqQuery.data.value ?? []);
  const capas = computed(() => capasQuery.data.value ?? []);
  const latestDisposition = computed(
    () => dispositionsQuery.data.value?.[0] ?? null
  );

  const readiness = ref<LockReadinessSnapshot | null>(null);
  const lockResult = ref<StudyLockEnforcementResult | null>(null);
  const binderResult = ref<InspectionBinderSummary | null>(null);
  const banner = ref<{ tone: "success" | "error"; text: string } | null>(null);
  const ctqModalOpen = ref(false);
  const capaModalOpen = ref(false);
  const closeCapaTarget = ref<AssureCapaSummary | null>(null);
  const signatureAction = ref<"lock" | "binder" | null>(null);

  function setBanner(tone: "success" | "error", text: string): void {
    banner.value = { tone, text };
  }

  async function runAction(
    work: () => Promise<void>,
    successText: string,
    fallbackError: string
  ): Promise<void> {
    if (!studyKey.value || !tenantKey.value) return;
    try {
      await work();
      setBanner("success", successText);
    } catch (err) {
      setBanner(
        "error",
        err instanceof Error && err.message ? err.message : fallbackError
      );
    }
  }

  async function handleRefresh(): Promise<void> {
    await Promise.all([
      ctqQuery.refetch(),
      capasQuery.refetch(),
      scope.capabilitiesQuery.refetch(),
      ...(scope.canReadDisposition.value ? [dispositionsQuery.refetch()] : []),
    ]);
  }

  const handleRegisterCtq = (
    p: Omit<RegisterCtqFactorInput, "tenantKey" | "studyKey">
  ) =>
    runAction(
      async () => {
        await registerCtqMutation.mutateAsync({
          tenantKey: tenantKey.value,
          studyKey: studyKey.value!,
          ...p,
        });
        ctqModalOpen.value = false;
      },
      `Registered CTQ factor ${p.factorCode}.`,
      "Unable to register CTQ factor."
    );

  const handleOpenCapa = (
    p: Omit<OpenAssureCapaInput, "tenantKey" | "studyKey">
  ) =>
    runAction(
      async () => {
        await openCapaMutation.mutateAsync({
          tenantKey: tenantKey.value,
          studyKey: studyKey.value!,
          ...p,
        });
        capaModalOpen.value = false;
      },
      `Opened CAPA record ${p.capaCode}.`,
      "Unable to open CAPA record."
    );

  const handleCloseCapa = (resolutionReason: string) => {
    const target = closeCapaTarget.value;
    if (!target?.capa_id) return;
    return runAction(
      async () => {
        await closeCapaMutation.mutateAsync({
          capaId: target.capa_id,
          tenantKey: tenantKey.value,
          studyKey: studyKey.value!,
          resolutionReason,
        });
        closeCapaTarget.value = null;
      },
      `Closed CAPA ${target.capa_code}.`,
      "Unable to close CAPA record."
    );
  };

  const handleEvaluateReadiness = () =>
    runAction(
      async () => {
        readiness.value = await evalReadinessMutation.mutateAsync({
          tenantKey: tenantKey.value,
          studyKey: studyKey.value!,
          reasonForChange: "Evaluate database lock readiness",
        });
      },
      "Lock readiness snapshot updated.",
      "Unable to evaluate lock readiness."
    );

  const qualitySignConfig = computed(() => ({
    url:
      signatureAction.value === "lock"
        ? studyKey.value
          ? `/api/v1/assure/studies/${encodeURIComponent(studyKey.value)}/lock`
          : ""
        : "/api/v1/assure/inspection-binder",
    semantic:
      signatureAction.value === "lock"
        ? "ASSURE_STUDY_LOCK"
        : "ASSURE_INSPECTION_BINDER",
    attestation: scope.buildQualityAttestation(
      signatureAction.value,
      readiness.value?.evaluated_at_utc
        ? `Snapshot ${readiness.value.evaluated_at_utc.slice(0, 19)}Z`
        : undefined,
      lockResult.value?.signature_receipt_id ||
        binderResult.value?.binder_digest_sha256
    ),
  }));

  async function handleSignedQualityAction(
    sigToken: string,
    _meaningCode: string,
    metadata: { signingReason?: string; meaningLabel?: string }
  ): Promise<unknown> {
    const action = signatureAction.value;
    if (!action || !sigToken.trim() || !studyKey.value || !tenantKey.value) {
      throw new Error("Missing study scope or Part 11 signature token.");
    }
    const reason = (
      metadata.signingReason ||
      metadata.meaningLabel ||
      "Governed quality action"
    ).trim();
    if (action === "lock") {
      lockResult.value = await lockStudyMutation.mutateAsync({
        tenantKey: tenantKey.value,
        studyKey: studyKey.value,
        signerDisplayName: signerDisplayName.value,
        reasonForChange: reason,
        sigToken: sigToken.trim(),
      });
      setBanner("success", "Study database lock executed.");
      return lockResult.value;
    }
    binderResult.value = await binderMutation.mutateAsync({
      tenantKey: tenantKey.value,
      studyKey: studyKey.value,
      studyCode: studyDisplayLabel.value,
      signerDisplayName: signerDisplayName.value,
      reasonForChange: reason,
      sigToken: sigToken.trim(),
    });
    setBanner("success", "Inspection binder compiled and verified.");
    return binderResult.value;
  }

  return {
    scope,
    ctqQuery,
    ctqFactors,
    capas,
    latestDisposition,
    readiness,
    lockResult,
    binderResult,
    banner,
    ctqModalOpen,
    capaModalOpen,
    closeCapaTarget,
    signatureAction,
    registerCtqMutation,
    openCapaMutation,
    closeCapaMutation,
    evalReadinessMutation,
    lockStudyMutation,
    binderMutation,
    qualitySignConfig,
    setBanner,
    handleRefresh,
    handleRegisterCtq,
    handleOpenCapa,
    handleCloseCapa,
    handleEvaluateReadiness,
    handleSignedQualityAction,
  };
}
