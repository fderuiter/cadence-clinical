import { ApiError, requestGatewayJson, unwrapResponse } from "../client";
import { describeKernelError, kernelClient, mutationHeaders } from "./shared";
import type {
  KernelProtocolDraftSummary,
  KernelProtocolImportRequest,
} from "./studies";

export {
  executeAmendmentImpact,
  executeGetProtocolDesignSummary,
  executeListProtocolTemplates,
  executeSimulate,
} from "./studies.transport";
export { executePreviewStudyRulePack } from "./validation.transport";

export async function executeProtocolDraftImport({
  studyRef,
  file,
  content,
  fileName,
  format,
  templateIds,
  templateAssignments,
  replaceForms = false,
  amendmentClassification,
  transitionPolicy,
  expectedVersionRef,
  reason,
  idempotencyKey,
}: KernelProtocolImportRequest): Promise<KernelProtocolDraftSummary> {
  const serializedAssignments =
    templateAssignments && templateAssignments.length > 0
      ? templateAssignments.map((assignment) => ({
          template_id: assignment.templateId,
          activity_ids: assignment.activityIds,
        }))
      : null;

  if (file) {
    const formData = new FormData();
    formData.append("file", file);
    if (templateIds && templateIds.length > 0) {
      for (const tplId of templateIds) {
        formData.append("template_ids", tplId);
      }
    }
    if (serializedAssignments) {
      formData.append(
        "template_assignments",
        JSON.stringify(serializedAssignments)
      );
    }
    if (replaceForms) {
      formData.append("replace_forms", "true");
    }
    if (amendmentClassification) {
      formData.append("amendment_classification", amendmentClassification);
    }
    if (transitionPolicy) {
      formData.append("transition_policy", transitionPolicy);
    }
    if (expectedVersionRef) {
      formData.append("expected_version_ref", expectedVersionRef);
    }

    try {
      return await requestGatewayJson<KernelProtocolDraftSummary>(
        `/api/v1/kernel/studies/${encodeURIComponent(studyRef)}/protocol-imports`,
        {
          method: "POST",
          headers: mutationHeaders(reason, idempotencyKey),
          body: formData,
        }
      );
    } catch (error) {
      if (error instanceof ApiError) {
        throw new ApiError(
          describeKernelError(error),
          error.status,
          error.statusText,
          error.data
        );
      }
      throw error;
    }
  }

  return unwrapResponse(
    kernelClient.POST("/api/v1/kernel/studies/{studyRef}/protocol-imports", {
      params: { path: { studyRef } },
      body: {
        content: content ?? null,
        file_name: fileName ?? null,
        format: format ?? null,
        template_ids:
          templateIds && templateIds.length > 0 ? templateIds : null,
        replace_forms: replaceForms,
        template_assignments: serializedAssignments,
        amendment_classification: amendmentClassification ?? null,
        transition_policy: transitionPolicy ?? null,
        expected_version_ref: expectedVersionRef ?? null,
      },
      headers: mutationHeaders(reason, idempotencyKey),
    })
  );
}
