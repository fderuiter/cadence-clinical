/**
 * Cohesive assurance helpers for RulesView: live USDM form/field derivation,
 * Blueprint rule assurance payload construction, deterministic local validation,
 * and XPath dry-run preview compilation.
 */
import { validateNumericBounds } from "ui/signing";
import {
  detectRuleCycles,
  extractFieldReferences,
  validateVisibilityCondition,
} from "../assuranceEvaluator.js";

function pushUnique(list, seen, entry) {
  if (!entry.id || seen.has(entry.id)) return;
  seen.add(entry.id);
  list.push(entry);
}

function addFormEntries(derived, seen, items, getId, getName) {
  for (const item of items || []) {
    const id = getId(item);
    pushUnique(derived, seen, { id, name: getName(item) || id });
  }
}

export function deriveStudyFormsFromUsdm(usdm = {}) {
  const derived = [];
  const seen = new Set();
  addFormEntries(
    derived,
    seen,
    usdm.forms,
    (f) => f.id || f.form_id || f.name,
    (f) => f.name || f.label
  );
  addFormEntries(
    derived,
    seen,
    usdm.rows,
    (r) => r.activity_id || r.id,
    (r) => r.activity_name || r.name
  );
  addFormEntries(
    derived,
    seen,
    usdm.encounters,
    (e) => e.encounter_id || e.id,
    (e) => e.encounter_name || e.name
  );
  return derived;
}

function addFieldEntries(derived, seen, items, fallbackFormId = "") {
  for (const item of items || []) {
    const id = item.id || item.itemId || item.field_id || item.item_id;
    const formId = item.formId || item.form_id || fallbackFormId;
    pushUnique(derived, seen, {
      id,
      name: item.label ? `${item.label} (${id})` : id,
      formId,
    });
  }
}

export function deriveStudyFieldsFromUsdm(usdm = {}, ecrfFields = []) {
  const derived = [];
  const seen = new Set();
  addFieldEntries(derived, seen, ecrfFields);
  addFieldEntries(derived, seen, usdm.items);
  for (const form of usdm.forms || []) {
    const formId = form.id || form.form_id || form.name || "";
    addFieldEntries(derived, seen, form.items || form.fields, formId);
  }
  return derived;
}

export function parseDerivedDependenciesList(rawValue) {
  return String(rawValue || "")
    .split(",")
    .map((d) => d.trim())
    .filter(Boolean);
}

function buildNumericBounds(ruleType, numericMin, numericMax) {
  const hasMin = numericMin !== "" && numericMin !== null;
  const hasMax = numericMax !== "" && numericMax !== null;
  if (ruleType !== "constraint" || (!hasMin && !hasMax)) return null;
  return {
    min: hasMin ? Number(numericMin) : null,
    max: hasMax ? Number(numericMax) : null,
    answer_type: "numeric",
  };
}

function buildExistingRuleEdges(activeRules, editingRuleId) {
  return (activeRules || [])
    .filter((r) => r.id !== editingRuleId && r.target_field)
    .map((r) => ({
      rule_id: String(r.id || r.target_field),
      type: String(r.type || "skip_logic"),
      target_field: String(r.target_field),
      dependencies: Array.from(
        new Set([
          ...(Array.isArray(r.dependencies) ? r.dependencies : []),
          ...extractFieldReferences(r.condition),
        ])
      ),
    }));
}

export function buildRuleAssurancePayload({
  ruleType,
  targetField,
  targetForm,
  ruleAction,
  queryMessage,
  numericMin,
  numericMax,
  derivedDependencies,
  condition,
  knownFieldIds,
  activeRules,
  editingRuleId,
}) {
  const explicitDeps =
    ruleType === "derived_field"
      ? parseDerivedDependenciesList(derivedDependencies)
      : [];
  const dependencies = Array.from(
    new Set([...explicitDeps, ...extractFieldReferences(condition)])
  );

  return {
    type: ruleType,
    condition,
    target_field: ruleType !== "cross_form_check" ? targetField || null : null,
    target_form: ruleType === "skip_logic" ? targetForm || null : null,
    action: ruleType === "skip_logic" ? ruleAction : null,
    query_message:
      ruleType !== "skip_logic" && ruleType !== "derived_field"
        ? queryMessage || null
        : null,
    known_field_ids: knownFieldIds,
    numeric_bounds: buildNumericBounds(ruleType, numericMin, numericMax),
    dependencies: dependencies.length > 0 ? dependencies : null,
    existing_rules: buildExistingRuleEdges(activeRules, editingRuleId),
  };
}

function collectVisibilityFailures(payload, knownFieldIds) {
  if (payload.type !== "skip_logic" || knownFieldIds.length === 0) return [];
  const failures = [];
  if (payload.target_field && !knownFieldIds.includes(payload.target_field)) {
    failures.push(
      `Visibility target field '${payload.target_field}' does not exist in the study schema.`
    );
  }
  const visCheck = validateVisibilityCondition(
    payload.condition,
    knownFieldIds
  );
  if (!visCheck.valid) {
    failures.push(...visCheck.diagnostics.map((d) => d.message));
  }
  return failures;
}

function collectCycleDiagnostics(payload, editingRuleId) {
  const isGraphRule =
    payload.type === "skip_logic" || payload.type === "derived_field";
  if (!isGraphRule || !payload.target_field) return [];
  const dagRules = [
    ...(payload.existing_rules || []).map((r) => ({
      id: r.rule_id,
      target_field: r.target_field,
      dependencies: r.dependencies,
    })),
    {
      id: editingRuleId || "candidate-rule",
      target_field: payload.target_field,
      dependencies: payload.dependencies || [],
      condition: payload.condition,
    },
  ];
  const dag = detectRuleCycles(dagRules);
  return dag.hasCycles ? dag.cycles : [];
}

export function validateRuleAssuranceLocally(
  payload,
  knownFieldIds,
  editingRuleId
) {
  const failures = [];
  if (payload.numeric_bounds) {
    const boundsResult = validateNumericBounds(
      payload.numeric_bounds.min,
      payload.numeric_bounds.max
    );
    if (!boundsResult.valid && boundsResult.message) {
      failures.push(boundsResult.message);
    }
  }
  failures.push(...collectVisibilityFailures(payload, knownFieldIds));
  const cycles = collectCycleDiagnostics(payload, editingRuleId);
  return { failures, cycles };
}

function compileFunctionNode(node) {
  const fnName = node.operator === "is_empty" ? "empty" : "not(empty";
  const closing = node.operator === "is_not_empty" ? ")" : "";
  return `${fnName}(${compilePreviewXpath(node.operands[0])})${closing}`;
}

export function compilePreviewXpath(node) {
  if (!node) return "";
  if (node.type === "constant") {
    return typeof node.value === "string"
      ? `'${node.value}'`
      : String(node.value);
  }
  if (node.type === "field_ref") {
    const prefix = node.field_ref.form_id ? `${node.field_ref.form_id}/` : "";
    return `/clinical_data/${prefix}${node.field_ref.field_id}`;
  }
  if (node.type === "function") return compileFunctionNode(node);
  if (node.type === "comparison") {
    const op = node.operator === "==" ? "=" : node.operator;
    return `(${compilePreviewXpath(node.operands[0])} ${op} ${compilePreviewXpath(node.operands[1])})`;
  }
  if (node.type === "logical") {
    const ops = node.operands
      .map(compilePreviewXpath)
      .join(` ${node.operator.toUpperCase()} `);
    return `(${ops})`;
  }
  return "";
}

export async function runRuleDryRunPreview(
  rulesApi,
  studyId,
  payload,
  localCheck
) {
  try {
    let validationData = null;
    try {
      validationData = await rulesApi.validateStudyRule(
        studyId,
        payload,
        "Rule compilation preview"
      );
    } catch (vErr) {
      console.warn("Live-validation endpoint returned errors:", vErr);
    }

    const data = await rulesApi.previewStudyRule(
      studyId,
      payload,
      "Rule compilation preview"
    );
    const serverFailures = [
      ...(data.failures || []),
      ...(validationData?.diagnostics || [])
        .filter((d) => d.severity === "error")
        .map((d) => d.message),
    ];
    const serverCycles = [
      ...(data.circular_cycles || []),
      ...(validationData?.circular_cycles || []),
    ];

    return {
      xpath: data.xpath,
      failures: Array.from(
        new Set([...localCheck.failures, ...serverFailures])
      ),
      cycles: Array.from(new Set([...localCheck.cycles, ...serverCycles])),
    };
  } catch (err) {
    console.warn(
      "Dry-run preview API failed, performing fallback local compilation:",
      err
    );
    return {
      xpath: compilePreviewXpath(payload.condition),
      failures: localCheck.failures,
      cycles: localCheck.cycles,
    };
  }
}
