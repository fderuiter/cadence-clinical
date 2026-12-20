/**
 * Cohesive assurance helpers for MdrView explicit-apply live authoring:
 * line-number lookup, local deterministic specification validation,
 * and kernel-authoritative validation request/response handling.
 */
import { validateNumericBounds } from "ui/signing";
import {
  detectRuleCycles,
  validateVisibilityCondition,
} from "../assuranceEvaluator.js";

export const ASSURANCE_DIAGNOSTIC_COLUMNS = [
  { key: "item_id", label: "Question" },
  { key: "rule_type", label: "Rule Type" },
  { key: "message", label: "Diagnostic" },
  { key: "action", label: "Action", align: "right" },
];

export function findLineNumberForToken(text, token) {
  if (!text || !token) return null;
  const lines = text.split("\n");
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].includes(token)) return i + 1;
  }
  return null;
}

function validateItemBounds(item, itemId, label, rawText, diagnostics) {
  if (!item?.numericBounds) return;
  const check = validateNumericBounds(
    item.numericBounds.min,
    item.numericBounds.max
  );
  if (check.valid) return;
  diagnostics.push({
    item_id: label,
    rule_type: "Numeric bounds",
    severity: "error",
    message: check.message,
    line_number:
      findLineNumberForToken(rawText, '"min"') ||
      findLineNumberForToken(rawText, `"${itemId}"`),
  });
}

function validateItemVisibility(
  item,
  itemId,
  label,
  knownIds,
  rawText,
  diagnostics
) {
  if (!item?.visibleWhen || knownIds.length === 0) return;
  const vis = validateVisibilityCondition(item.visibleWhen, knownIds);
  for (const diag of vis.diagnostics) {
    diagnostics.push({
      item_id: label,
      rule_type: "Visibility",
      severity: "error",
      message: diag.message,
      line_number: findLineNumberForToken(rawText, `"${itemId}"`),
    });
  }
}

function validateCalculatedCyclesLocally(items, rawText, diagnostics) {
  const calcRules = items
    .filter((item) => item?.calculatedAnswer)
    .map((item) => ({
      id: String(item.id || item.itemId || ""),
      target_field: String(item.id || item.itemId || ""),
      dependencies: Array.isArray(item.calculatedAnswer.dependencies)
        ? item.calculatedAnswer.dependencies
        : [],
    }));
  if (calcRules.length === 0) return;

  const dag = detectRuleCycles(calcRules);
  for (const cycle of dag.cycles) {
    diagnostics.push({
      item_id: calcRules[0].target_field || "calculatedAnswer",
      rule_type: "Calculated answer",
      severity: "error",
      message: cycle,
      line_number:
        findLineNumberForToken(rawText, '"dependencies"') ||
        findLineNumberForToken(rawText, '"calculatedAnswer"'),
    });
  }
}

export function validateSpecificationLocally(parsed, rawText) {
  const diagnostics = [];
  const items = Array.isArray(parsed?.items) ? parsed.items : [];
  const knownIds = items
    .map((item) => String(item?.id || item?.itemId || "").trim())
    .filter(Boolean);

  for (const item of items) {
    const itemId = String(item?.id || item?.itemId || "unknown").trim();
    const label = item?.label ? `${item.label} (${itemId})` : itemId;
    validateItemBounds(item, itemId, label, rawText, diagnostics);
    validateItemVisibility(item, itemId, label, knownIds, rawText, diagnostics);
  }
  validateCalculatedCyclesLocally(items, rawText, diagnostics);
  return diagnostics;
}

export function focusTextareaLine(el, text, lineNumber) {
  if (!el || !lineNumber) return null;
  const lines = String(text || "").split("\n");
  const clamped = Math.max(1, Math.min(lineNumber, lines.length));
  let start = 0;
  for (let i = 0; i < clamped - 1; i++) start += lines[i].length + 1;
  const end = start + (lines[clamped - 1]?.length || 0);
  el.focus();
  if (typeof el.setSelectionRange === "function") {
    el.setSelectionRange(start, end);
  }
  return clamped;
}

function buildKernelErrorOutcome(err) {
  const status = err?.status ?? null;
  const isPermissionDenied = status === 401 || status === 403;
  const message = isPermissionDenied
    ? "Permission denied: you do not have Blueprint authoring authority to apply this specification."
    : err?.message ||
      "Terminology or kernel assurance service unavailable — certification blocked.";
  return {
    ok: false,
    parsed: null,
    diagnostics: [
      {
        item_id: "specification",
        rule_type: isPermissionDenied ? "Authorization" : "Terminology binding",
        severity: "error",
        message,
        line_number: 1,
      },
    ],
    toast: {
      tone: "error",
      title: isPermissionDenied
        ? "Authorization Denied"
        : "Validation Unavailable",
      message,
    },
  };
}

function parseCandidateStructure(rawText) {
  let parsed;
  try {
    parsed = JSON.parse(rawText);
  } catch (err) {
    return {
      ok: false,
      parsed: null,
      parseError: err,
      diagnostics: [
        {
          item_id: "specification",
          rule_type: "JSON syntax",
          severity: "error",
          message: err?.message || "Failed to parse USDM JSON.",
          line_number: 1,
        },
      ],
    };
  }

  const hasScheduleOrItems =
    Boolean(parsed?.visits) ||
    Boolean(parsed?.encounters) ||
    Array.isArray(parsed?.items);
  if (!hasScheduleOrItems) {
    return {
      ok: false,
      parsed: null,
      diagnostics: [
        {
          item_id: "specification",
          rule_type: "Structure",
          severity: "error",
          message:
            "Invalid USDM Structure! Must contain 'visits', 'encounters', or 'items'.",
          line_number: 1,
        },
      ],
      toast: {
        tone: "error",
        title: "Invalid USDM Structure",
        message:
          "Invalid USDM Structure! Must contain either 'visits' or 'encounters'.",
      },
    };
  }
  return { ok: true, parsed, diagnostics: [] };
}

async function callKernelValidation(
  blueprintApi,
  rawText,
  studyKey,
  expectedRevision,
  parsed
) {
  try {
    const validation = await blueprintApi.validateSpecification({
      specificationJson: rawText,
      studyKey,
      expectedRevision,
      validateTerminology: true,
      reasonForChange: "Blueprint specification assurance validation",
    });

    if (validation.valid && !validation.certification_blocked) {
      return { ok: true, parsed, diagnostics: [] };
    }
    const diagnostics =
      validation.diagnostics && validation.diagnostics.length > 0
        ? validation.diagnostics
        : [
            {
              item_id: "specification",
              rule_type: "Kernel assurance",
              severity: "error",
              message:
                "Kernel validation rejected this specification. Certification blocked.",
              line_number: 1,
            },
          ];
    return { ok: false, parsed: null, diagnostics };
  } catch (err) {
    return buildKernelErrorOutcome(err);
  }
}

export async function validateCandidateDefinition({
  rawText,
  demoMode,
  blueprintApi,
  studyKey,
  expectedRevision,
}) {
  const structural = parseCandidateStructure(rawText);
  if (!structural.ok) return structural;

  const localDiagnostics = validateSpecificationLocally(
    structural.parsed,
    rawText
  );
  if (localDiagnostics.length > 0) {
    return { ok: false, parsed: null, diagnostics: localDiagnostics };
  }

  if (demoMode) {
    return { ok: true, parsed: structural.parsed, diagnostics: [] };
  }

  return callKernelValidation(
    blueprintApi,
    rawText,
    studyKey,
    expectedRevision,
    structural.parsed
  );
}
