import { computed, ref, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { requestStepUpSignature } from "../../api/signatureVerification";
import { useAuthStore } from "../../stores/auth.js";
import { useToastStore } from "../../stores/toasts.js";
import type { DoaPropagationReceipt } from "../useAtlasQueries";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import { loadAtlasQueries, loadAttestation } from "./lazyLoaders";

export const DOA_TABLE_COLUMNS = [
  {
    key: "staff_user_id",
    label: "Staff",
    rowHeader: true,
    sticky: "left",
    cardRole: "identifier",
    sortable: true,
  },
  { key: "task_codes", label: "Delegated tasks", cardRole: "title" },
  { key: "start_date", label: "Start date", sortable: true },
  { key: "status", label: "Status", cardRole: "status", sortable: true },
  { key: "actions", label: "Actions", sticky: "right", cardRole: "actions" },
];

export function resolveDelegationStatus(rec: {
  is_active: boolean;
  end_date: string | null;
  signed_off: boolean;
}): "ACTIVE" | "PENDING_PI_SIGNATURE" | "REVOKED" {
  if (!rec.is_active || rec.end_date) return "REVOKED";
  return rec.signed_off ? "ACTIVE" : "PENDING_PI_SIGNATURE";
}

export function downloadDoaPdfBlob(site: string, blob: Blob) {
  const url = window.URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = `DOA_Log_${site}.pdf`;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  window.URL.revokeObjectURL(url);
}

export interface PendingAtlasDoaAction {
  operation: "grant" | "revoke";
  assigneeActorId: string;
  capability: string;
  scopeKey: string | null;
  reasonForChange: string;
}

export interface MappedDelegationRow {
  record_id: string;
  site_id: string;
  staff_user_id: string;
  task_codes: string[];
  start_date: string;
  end_date: string | null;
  is_active: boolean;
  signed_off: boolean;
  reason_for_change: string;
  created_by: string;
  version_index: number;
}

export function mapAtlasReceiptsToDoaRows(
  site: string,
  receipts: DoaPropagationReceipt[]
): MappedDelegationRow[] {
  return receipts.map((receipt) => {
    const revoked = receipt.status === "REVOKED";
    return {
      record_id: receipt.assignment_record_id,
      site_id: site,
      staff_user_id: receipt.assignee_actor_id,
      task_codes: [receipt.capability],
      start_date: receipt.recorded_at_utc,
      end_date: revoked ? receipt.recorded_at_utc : null,
      is_active: !revoked,
      signed_off: true,
      reason_for_change: revoked
        ? "Revoked in Cadence Atlas"
        : "Propagated in Cadence Atlas",
      created_by: "atlas-doa",
      version_index: 1,
    };
  });
}

export function useLiveDelegationController(options: {
  studyKey: Ref<string>;
  siteInput: Ref<string>;
  saving: Ref<boolean>;
  onGrantReset: () => void;
  onRevokeReset: () => void;
  onReload: () => Promise<void>;
}) {
  const authStore = useAuthStore();
  const toasts = useToastStore();

  const signerUsername = computed(
    () =>
      authStore.identity?.username ||
      authStore.user?.username ||
      authStore.userId ||
      "pi_user"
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

  const isLiveAtlasDoaScope = computed(
    () =>
      !isDemoBuild() &&
      isUuidLike(options.studyKey.value) &&
      isUuidLike(options.siteInput.value.trim())
  );

  const pendingAtlasDoaAction = ref<PendingAtlasDoaAction | null>(null);
  const atlasDoaModalError = ref("");
  const atlasDoaAttestation = ref<Part11AttestationContext | null>(null);

  async function refreshAtlasDoaAttestation(pending: PendingAtlasDoaAction) {
    const mod = await loadAttestation();
    if (!mod || !pendingAtlasDoaAction.value) return;
    const isRevoke = pending.operation === "revoke";
    const cap = pending.capability ?? "Delegation";
    const assignee = pending.assigneeActorId ?? "Site Staff";
    atlasDoaAttestation.value = mod.buildWorkspaceAttestation({
      username: signerUsername.value,
      signerName: signerDisplayName.value,
      verifiedRole: "Site PI",
      recordTitle: isRevoke
        ? `Revoke ${cap} for ${assignee}`
        : `Grant ${cap} to ${assignee}`,
      recordType: "Atlas Delegation of Authority",
      recordVersion: "v1.0",
      recordScope: options.siteInput.value.trim(),
      reasons: [
        isRevoke ? "PI Authority Revocation" : "PI Delegation of Authority",
      ],
    });
  }

  async function loadLiveDelegations(
    site: string
  ): Promise<MappedDelegationRow[]> {
    const atlas = await loadAtlasQueries();
    if (!atlas) return [];
    const study = options.studyKey.value;
    const receipts = await atlas.atlasQueryClient.fetchQuery({
      queryKey: [atlas.ATLAS_QUERY_KEY_PREFIX, "delegation", study, site],
      queryFn: () => atlas.atlasApi.listDelegations(study, site),
    });
    return mapAtlasReceiptsToDoaRows(site, receipts);
  }

  async function executeAtlasDoaSignature(
    payload: ClinicalSignatureSubmitPayload
  ): Promise<PendingAtlasDoaAction> {
    const pending = pendingAtlasDoaAction.value;
    if (!pending) throw new Error("No pending Atlas delegation action.");
    const atlas = await loadAtlasQueries();
    if (!atlas) throw new Error("Atlas delegation unavailable in demo mode.");
    const study = options.studyKey.value;
    const site = options.siteInput.value.trim();
    const verification = await requestStepUpSignature({
      username: payload.username,
      password: payload.password,
      totp: payload.totp,
      action: atlas.buildAtlasDoaSignatureAction(
        pending.operation,
        study,
        site,
        pending.assigneeActorId,
        pending.capability,
        pending.scopeKey
      ),
      semanticAction:
        pending.operation === "grant"
          ? atlas.ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION
          : atlas.ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION,
    });
    const mutationInput = {
      tenantKey: tenantId.value || study,
      studyKey: study,
      siteKey: site,
      assigneeActorId: pending.assigneeActorId,
      capability: pending.capability,
      scopeKey: pending.scopeKey,
      signerDisplayName: signerDisplayName.value,
      signingIntent: payload.meaningLabel,
      reasonForChange: pending.reasonForChange,
      sigToken: verification.sig_token,
    };
    if (pending.operation === "grant") {
      await atlas.atlasApi.grantDelegation(mutationInput);
    } else {
      await atlas.atlasApi.revokeDelegation(mutationInput);
    }
    atlas.invalidateAtlasDelegation(study, site);
    return pending;
  }

  function queueAction(
    operation: "grant" | "revoke",
    assigneeActorId: string,
    capability: string,
    reasonForChange: string
  ) {
    atlasDoaModalError.value = "";
    atlasDoaAttestation.value = null;
    const pending: PendingAtlasDoaAction = {
      operation,
      assigneeActorId,
      capability,
      scopeKey: null,
      reasonForChange,
    };
    pendingAtlasDoaAction.value = pending;
    void refreshAtlasDoaAttestation(pending);
  }

  async function submitAtlasDoaSignature(
    payload: ClinicalSignatureSubmitPayload
  ) {
    options.saving.value = true;
    atlasDoaModalError.value = "";
    try {
      const completed = await executeAtlasDoaSignature(payload);
      if (completed.operation === "grant") {
        options.onGrantReset();
        toasts.push({
          tone: "success",
          title: "Delegation granted",
          message: `Atlas authority propagated for ${completed.assigneeActorId}.`,
        });
      } else {
        options.onRevokeReset();
        toasts.push({
          tone: "success",
          title: "Delegation revoked",
          message: `Atlas authority revoked for ${completed.assigneeActorId}.`,
        });
      }
      pendingAtlasDoaAction.value = null;
      await options.onReload();
    } catch (err) {
      atlasDoaModalError.value =
        err instanceof Error ? err.message : "Delegation action failed.";
      toasts.apiError("Atlas delegation update failed", err);
    } finally {
      options.saving.value = false;
    }
  }

  return {
    isLiveAtlasDoaScope,
    pendingAtlasDoaAction,
    atlasDoaModalError,
    atlasDoaAttestation,
    loadLiveDelegations,
    queueAction,
    submitAtlasDoaSignature,
  };
}
