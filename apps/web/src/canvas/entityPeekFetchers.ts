import { kernelApi } from "../api/kernelApi";
import { sanitizeDisplayLabel } from "./entityPeekResolver";
import {
  findZoomStep,
  humanizeStatus,
  isAccessDeniedError,
  type GenericPeekData,
} from "./entityPeekFormatters";

export { fetchSubjectPeek } from "./peek/fetchSubjectPeek";
export { fetchSitePeek } from "./peek/fetchSitePeek";
export { fetchProtocolPeek } from "./peek/fetchProtocolPeek";

function buildRestrictedGeneric(
  accessState: "masked" | "unauthorized",
  kindLabel: string,
  studyCode: string
): GenericPeekData {
  return {
    accessState,
    title: `Restricted ${kindLabel.toLowerCase()}`,
    kindLabel,
    statusLabel: "Restricted",
    studyCode,
    siteCode: "",
  };
}

function buildGenericPeekData(
  node: Awaited<ReturnType<typeof kernelApi.getNode>> | null,
  zoomSteps: Awaited<ReturnType<typeof kernelApi.getZoomPath>> | null,
  fallbackStudyCode: string,
  fallbackLabel: string,
  kindLabel: string
): GenericPeekData {
  const zoomStudy = findZoomStep(zoomSteps, "study");
  const zoomSite =
    findZoomStep(zoomSteps, "study_site") || findZoomStep(zoomSteps, "site");
  const titleSource = node?.title || node?.code || fallbackLabel;
  return {
    accessState: "ok",
    title: sanitizeDisplayLabel(titleSource, kindLabel),
    kindLabel,
    statusLabel: node?.status ? humanizeStatus(node.status) : "",
    studyCode: sanitizeDisplayLabel(
      zoomStudy?.label || fallbackStudyCode,
      fallbackStudyCode
    ),
    siteCode: sanitizeDisplayLabel(zoomSite?.label, ""),
  };
}

export async function fetchGenericPeek(
  nodeRef: string,
  fallbackStudyCode: string,
  fallbackLabel: string,
  kindLabel: string,
  signal?: AbortSignal
): Promise<GenericPeekData> {
  if (nodeRef.startsWith("masked:")) {
    return buildRestrictedGeneric("masked", kindLabel, fallbackStudyCode);
  }

  const readOptions = signal ? { signal } : undefined;
  const [nodeResult, zoomResult] = await Promise.allSettled([
    kernelApi.getNode(nodeRef, readOptions),
    kernelApi.getZoomPath(nodeRef, readOptions),
  ]);

  if (
    nodeResult.status === "rejected" &&
    isAccessDeniedError(nodeResult.reason)
  ) {
    return buildRestrictedGeneric("unauthorized", kindLabel, fallbackStudyCode);
  }
  if (nodeResult.status === "rejected" && zoomResult.status === "rejected") {
    throw nodeResult.reason;
  }

  const node = nodeResult.status === "fulfilled" ? nodeResult.value : null;
  if (node?.mask) {
    return buildRestrictedGeneric("masked", kindLabel, fallbackStudyCode);
  }

  const zoomSteps =
    zoomResult.status === "fulfilled" && Array.isArray(zoomResult.value)
      ? zoomResult.value
      : null;

  return buildGenericPeekData(
    node,
    zoomSteps,
    fallbackStudyCode,
    fallbackLabel,
    kindLabel
  );
}
