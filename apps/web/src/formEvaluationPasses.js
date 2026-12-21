import { validateVisibilityCondition } from "./assuranceEvaluator.js";

function evaluateFieldRelevance(
  field,
  values,
  knownFieldSet,
  recordDiagnostics,
  diagnostics,
  evaluateFn
) {
  if (!field.relevant) return true;
  if (knownFieldSet) {
    const check = validateVisibilityCondition(field.relevant, knownFieldSet);
    if (!check.valid) {
      if (recordDiagnostics) {
        for (const diag of check.diagnostics) {
          diagnostics.push({ itemId: field.id, ...diag });
        }
      }
      return false;
    }
  }
  return !Object.is(evaluateFn(field.relevant, values), false);
}

function purgeHiddenValue(fieldId, updatedValues, logPurge) {
  const val = updatedValues[fieldId];
  if (val === undefined || val === "" || val === null) return false;
  updatedValues[fieldId] = "";
  if (logPurge) {
    logPurge(
      fieldId,
      val,
      "System-initiated purge of inactive child variable due to parent value mutation"
    );
  }
  return true;
}

export function runFormEvaluationPasses(
  fields,
  currentValues,
  logPurge,
  options,
  evaluateFn
) {
  const updatedValues = { ...currentValues };
  const visibleFields = {};
  const diagnostics = Array.isArray(options?.diagnostics)
    ? options.diagnostics
    : [];
  const knownFieldSet = options?.knownFieldIds
    ? new Set(
        Array.from(options.knownFieldIds, (id) => String(id).trim()).filter(
          Boolean
        )
      )
    : null;

  let changed = true;
  let passes = 0;
  while (changed && passes < 10) {
    changed = false;
    passes++;
    for (const field of fields) {
      const isRelevant = evaluateFieldRelevance(
        field,
        updatedValues,
        knownFieldSet,
        passes === 1,
        diagnostics,
        evaluateFn
      );
      const wasVisible = !Object.is(visibleFields[field.id], false);
      if (visibleFields[field.id] === undefined || isRelevant !== wasVisible) {
        visibleFields[field.id] = isRelevant;
        changed = true;
      }
      if (!isRelevant && purgeHiddenValue(field.id, updatedValues, logPurge)) {
        changed = true;
      }
    }
  }

  return { visibleFields, updatedValues, diagnostics };
}
