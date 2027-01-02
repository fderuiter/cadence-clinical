import {
  issueCoordinatorLivenessFallback,
  type CoordinatorLivenessFallbackParams,
  type CoordinatorLivenessFallbackResponse,
} from "../api/execution/livenessFallback";

export function issueCoordinatorLivenessFallbackAction(
  params: CoordinatorLivenessFallbackParams
): Promise<CoordinatorLivenessFallbackResponse> {
  return issueCoordinatorLivenessFallback(params);
}
