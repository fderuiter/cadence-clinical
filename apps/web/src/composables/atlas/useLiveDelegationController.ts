import { computed, ref, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { useAuthStore } from "../../stores/auth.js";
import { useToastStore } from "../../stores/toasts.js";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import { loadAttestation } from "./lazyLoaders";
import { loadLiveAtlasActions } from "./liveAtlasLoader";
import {
  mapAtlasReceiptsToDoaRows,
  type MappedDelegationRow,
  type PendingAtlasDoaAction,
} from "./liveAtlasMappers";

export {
  mapAtlasReceiptsToDoaRows,
  type MappedDelegationRow,
  type PendingAtlasDoaAction,
};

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
  const isLiveAtlasDoaScope = computed(() => !isDemoBuild());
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

  const pendingAtlasDoaAction = ref<PendingAtlasDoaAction | null>(null);
  const atlasDoaModalError = ref("");
  const atlasDoaAttestation = ref<Part11AttestationContext | null>(null);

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

  async function loadLiveDelegations(site: string) {
    const ctx = await getActions();
    if (!ctx) {
      return {
        rows: [] as MappedDelegationRow[],
        siteDisplayCode: isUuidLike(site as string | undefined)
          ? "Selected site"
          : site.trim(),
        guidance: "",
      };
    }
    return ctx.actions.runLiveDelegationLoad(
      ctx.resolver,
      options.studyKey.value,
      site
    );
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
    void loadAttestation().then((mod) => {
      if (!mod || !pendingAtlasDoaAction.value) return;
      const isRevoke = pending.operation === "revoke";
      const rawSite = options.siteInput.value.trim();
      const siteDisplay = cachedResolver
        ? cachedResolver.resolveSiteDisplayCode(rawSite)
        : isUuidLike(rawSite)
          ? "Selected site"
          : rawSite;
      atlasDoaAttestation.value = mod.buildWorkspaceAttestation({
        username: signerUsername.value,
        signerName: signerDisplayName.value,
        verifiedRole: "Site PI",
        recordTitle: isRevoke
          ? `Revoke ${pending.capability} for ${pending.assigneeActorId}`
          : `Grant ${pending.capability} to ${pending.assigneeActorId}`,
        recordType: "Atlas Delegation of Authority",
        recordVersion: "v1.0",
        recordScope: siteDisplay,
        reasons: [
          isRevoke ? "PI Authority Revocation" : "PI Delegation of Authority",
        ],
      });
    });
  }

  async function submitAtlasDoaSignature(
    payload: ClinicalSignatureSubmitPayload
  ) {
    const pending = pendingAtlasDoaAction.value;
    if (!pending) return;
    options.saving.value = true;
    atlasDoaModalError.value = "";
    try {
      const ctx = await getActions();
      if (!ctx) throw new Error("Atlas delegation unavailable in demo mode.");
      const completed = await ctx.actions.runLiveDelegationSignature(
        ctx.resolver,
        {
          payload,
          pending,
          studyInput: options.studyKey.value,
          siteInput: options.siteInput.value,
          tenantId: tenantId.value,
          signerDisplayName: signerDisplayName.value,
        }
      );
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
