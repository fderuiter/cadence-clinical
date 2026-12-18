import { extractProblemErrorCode } from "ui/transport";
import { ApiError } from "../utils/apiErrors.js";
import type { components } from "./generated/execution_forms";

export type EcrfFormSummary =
  components["schemas"]["ExecutionForms_FormSummaryResponse"];

/** Normalizes an OpenAPI integer|string|undefined summary count to a non-negative integer. */
export function toFormSummaryCount(
  value: number | string | null | undefined
): number {
  const n = Number(value);
  return Number.isFinite(n) && n > 0 ? Math.trunc(n) : 0;
}

/** Normalizes a nullable OpenAPI signed integer (e.g. days_from_target, days_outside_window) to a finite integer or null. */
export function toSignedFormDayOffset(
  value: number | string | null | undefined
): number | null {
  if (value === null || value === undefined || value === "") return null;
  const n = Number(value);
  return Number.isFinite(n) ? Math.trunc(n) : null;
}

/** The kernel error code of a failed form or query call (`K.Collection.RevisionStale`, …), or null. */
export function formErrorCode(error: unknown): string | null {
  if (!(error instanceof ApiError)) return null;
  return extractProblemErrorCode(error);
}
