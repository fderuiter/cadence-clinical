import { atlasMonitoringAndDocumentsApi } from "./atlas/monitoringAndDocuments";
import { atlasStartupAndDelegationApi } from "./atlas/startupAndDelegation";

export * from "./atlas/types";
export {
  ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION,
  ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION,
  ATLAS_GREENLIGHT_CERTIFY_ACTION,
  ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION,
  atlasClient,
  buildAtlasDoaSignatureAction,
  buildAtlasGovernanceHeaders,
  buildAtlasGreenlightCertifySignatureAction,
  buildAtlasMonitoringReportSignatureAction,
} from "./atlas/shared";

export const atlasApi = {
  ...atlasStartupAndDelegationApi,
  ...atlasMonitoringAndDocumentsApi,
};
