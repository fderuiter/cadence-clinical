import {
  executionApi,
  type CoordinatorLivenessFallbackParams,
  type CoordinatorLivenessFallbackResponse,
} from "../api/executionApi";

export function issueCoordinatorLivenessFallbackAction(
  params: CoordinatorLivenessFallbackParams
): Promise<CoordinatorLivenessFallbackResponse> {
  return executionApi.issueCoordinatorLivenessFallback(params);
}
