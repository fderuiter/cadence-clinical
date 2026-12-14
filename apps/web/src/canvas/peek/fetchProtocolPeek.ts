import {
  kernelApi,
  type KernelProtocolDraftSummary,
  type KernelProtocolVersion,
} from "../../api/kernelApi";
import { sanitizeDisplayLabel } from "../entityPeekResolver";
import {
  findZoomStep,
  humanizeStatus,
  isAccessDeniedError,
  restrictedProtocol,
  resolveSiteTimeZone,
  type ProtocolPeekData,
} from "../entityPeekFormatters";
import { firstStr } from "./peekHostHelpers";

function countDesignItems(design: KernelProtocolDraftSummary | null): {
  formCount: number | null;
  itemCount: number | null;
} {
  const forms = Array.isArray(design?.forms) ? design.forms : null;
  if (!forms) return { formCount: null, itemCount: null };
  const itemCount = forms.reduce(
    (acc, f) => acc + (Array.isArray(f.items) ? f.items.length : 0),
    0
  );
  return { formCount: forms.length, itemCount };
}

function resolveVersionMeta(
  node: Awaited<ReturnType<typeof kernelApi.getNode>> | null,
  version: KernelProtocolVersion | null,
  fallbackLabel: string
) {
  const num = version?.number;
  const hasNum = num !== null && num !== undefined && String(num).trim() !== "";
  const versionLabel = hasNum
    ? `Version ${num}`
    : sanitizeDisplayLabel(
        firstStr(node?.code, fallbackLabel),
        "Protocol version"
      );
  const titleCandidate = firstStr(
    node?.title,
    hasNum ? `Protocol Version ${num}` : fallbackLabel
  );
  const parentNum = Number(num) > 1 ? Number(num) - 1 : null;
  return {
    versionLabel,
    title: sanitizeDisplayLabel(titleCandidate, versionLabel),
    parentVersionLabel: parentNum
      ? `Protocol Version ${parentNum}`
      : "Parent protocol version",
  };
}

function buildProtocolPeekData(params: {
  node: Awaited<ReturnType<typeof kernelApi.getNode>> | null;
  version: KernelProtocolVersion | null;
  design: KernelProtocolDraftSummary | null;
  zoomStudyLabel: string;
  fallbackStudyCode: string;
  fallbackLabel: string;
}): ProtocolPeekData {
  const {
    node,
    version,
    design,
    zoomStudyLabel,
    fallbackStudyCode,
    fallbackLabel,
  } = params;
  const meta = resolveVersionMeta(node, version, fallbackLabel);
  const counts = countDesignItems(design);
  const rawStatus = firstStr(version?.status, node?.status) || undefined;

  return {
    accessState: "ok",
    title: meta.title,
    versionLabel: meta.versionLabel,
    statusLabel: humanizeStatus(rawStatus),
    studyCode: sanitizeDisplayLabel(
      firstStr(zoomStudyLabel, fallbackStudyCode),
      fallbackStudyCode
    ),
    amendmentIntent: firstStr(version?.amendment_intent),
    withdrawalReason: firstStr(version?.withdrawal_reason),
    parentVersionRef: firstStr(version?.parent_version),
    parentVersionLabel: meta.parentVersionLabel,
    formCount: counts.formCount,
    itemCount: counts.itemCount,
    timeZone: resolveSiteTimeZone(null),
  };
}

function isDenied(result: PromiseSettledResult<unknown>): boolean {
  return result.status === "rejected" && isAccessDeniedError(result.reason);
}

async function fetchProtocolSources(nodeRef: string, signal?: AbortSignal) {
  const readOptions = signal ? { signal } : undefined;
  return Promise.allSettled([
    kernelApi.getNode(nodeRef, readOptions),
    kernelApi.getZoomPath(nodeRef, readOptions),
    typeof kernelApi.getProtocolVersion === "function"
      ? kernelApi.getProtocolVersion(nodeRef)
      : Promise.resolve(null as KernelProtocolVersion | null),
    typeof kernelApi.getProtocolDesignSummary === "function"
      ? kernelApi.getProtocolDesignSummary(nodeRef)
      : Promise.resolve(null as KernelProtocolDraftSummary | null),
  ]);
}

function settledVal<T>(result: PromiseSettledResult<T>): T | null {
  return result.status === "fulfilled" ? result.value : null;
}

function isAllProtocolRejected(
  a: PromiseSettledResult<unknown>,
  b: PromiseSettledResult<unknown>,
  c: PromiseSettledResult<unknown>
): boolean {
  return (
    a.status === "rejected" &&
    b.status === "rejected" &&
    c.status === "rejected"
  );
}

export async function fetchProtocolPeek(
  nodeRef: string,
  fallbackStudyCode: string,
  fallbackLabel: string,
  signal?: AbortSignal
): Promise<ProtocolPeekData> {
  if (nodeRef.startsWith("masked:")) {
    return restrictedProtocol("masked", fallbackStudyCode);
  }

  const [nodeResult, zoomResult, versionResult, designResult] =
    await fetchProtocolSources(nodeRef, signal);

  if (isDenied(nodeResult) || isDenied(versionResult)) {
    return restrictedProtocol("unauthorized", fallbackStudyCode);
  }
  if (isAllProtocolRejected(nodeResult, zoomResult, versionResult)) {
    throw (nodeResult as PromiseRejectedResult).reason;
  }

  const node = settledVal(nodeResult);
  const version = settledVal(versionResult);
  if (node?.mask || version?.mask) {
    return restrictedProtocol("masked", fallbackStudyCode);
  }

  const zoomRaw = settledVal(zoomResult);
  const zoomStudy = findZoomStep(
    Array.isArray(zoomRaw) ? zoomRaw : null,
    "study"
  );

  return buildProtocolPeekData({
    node,
    version,
    design: settledVal(designResult),
    zoomStudyLabel: firstStr(zoomStudy?.label),
    fallbackStudyCode,
    fallbackLabel,
  });
}
