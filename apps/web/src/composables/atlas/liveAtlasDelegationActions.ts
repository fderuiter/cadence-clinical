import type { ClinicalSignatureSubmitPayload } from "ui/components";
import {
  ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION,
  ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasDoaSignatureAction,
} from "../../api/atlasApi";
import { requestStepUpSignature } from "../../api/signatureVerification";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasQueryClient,
  invalidateAtlasDelegation,
} from "./queryClient";
import {
  mapAtlasReceiptsToDoaRows,
  type MappedDelegationRow,
  type PendingAtlasDoaAction,
} from "./liveAtlasMappers";
import type { useAtlasScopeResolver } from "./useAtlasScopeResolver";

type ScopeResolver = ReturnType<typeof useAtlasScopeResolver>;

export async function runLiveDelegationLoad(
  resolver: ScopeResolver,
  studyInput: string,
  siteInput: string
): Promise<{
  rows: MappedDelegationRow[];
  siteDisplayCode: string;
  guidance: string;
}> {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: studyInput,
    site: siteInput,
    requireSite: true,
  });
  if (scope.guidance || !scope.studyKey || !scope.siteKey) {
    return {
      rows: [],
      siteDisplayCode: scope.siteDisplayCode,
      guidance: scope.guidance,
    };
  }
  const studyKey = scope.studyKey;
  const siteKey = scope.siteKey;
  const receipts = await atlasQueryClient.fetchQuery({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "delegation", studyKey, siteKey],
    queryFn: () => atlasApi.listDelegations(studyKey, siteKey),
  });
  return {
    rows: mapAtlasReceiptsToDoaRows(scope.siteDisplayCode, receipts),
    siteDisplayCode: scope.siteDisplayCode,
    guidance: "",
  };
}

export async function runLiveDelegationSignature(
  resolver: ScopeResolver,
  params: {
    payload: ClinicalSignatureSubmitPayload;
    pending: PendingAtlasDoaAction;
    studyInput: string;
    siteInput: string;
    tenantId: string;
    signerDisplayName: string;
  }
) {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: params.studyInput,
    site: params.siteInput,
    requireSite: true,
  });
  if (scope.guidance || !scope.studyKey || !scope.siteKey) {
    throw new Error(
      scope.guidance || "Could not resolve study and site codes."
    );
  }
  const study = scope.studyKey;
  const site = scope.siteKey;
  const verification = await requestStepUpSignature({
    username: params.payload.username,
    password: params.payload.password,
    totp: params.payload.totp,
    action: buildAtlasDoaSignatureAction(
      params.pending.operation,
      study,
      site,
      params.pending.assigneeActorId,
      params.pending.capability,
      params.pending.scopeKey
    ),
    semanticAction:
      params.pending.operation === "grant"
        ? ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION
        : ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION,
  });
  const mutationInput = {
    tenantKey: params.tenantId || study,
    studyKey: study,
    siteKey: site,
    assigneeActorId: params.pending.assigneeActorId,
    capability: params.pending.capability,
    scopeKey: params.pending.scopeKey,
    signerDisplayName: params.signerDisplayName,
    signingIntent: params.payload.meaningLabel,
    reasonForChange: params.pending.reasonForChange,
    sigToken: verification.sig_token,
  };
  if (params.pending.operation === "grant") {
    await atlasApi.grantDelegation(mutationInput);
  } else {
    await atlasApi.revokeDelegation(mutationInput);
  }
  invalidateAtlasDelegation(study, site);
  return params.pending;
}
