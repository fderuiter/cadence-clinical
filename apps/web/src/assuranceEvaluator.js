/**
 * Deterministic form assurance helpers: AST field-reference extraction,
 * visibility validation, Kahn's DAG cycle detection, topological derived-field
 * evaluation, and fail-closed form visibility evaluation.
 */

function readFieldReferenceId(node) {
  const fieldRef = node.field_ref;
  const raw =
    fieldRef && fieldRef.field_id
      ? String(fieldRef.field_id).trim()
      : typeof node.value === "string"
        ? node.value.trim()
        : "";
  if (!raw) return "";
  return raw.includes("/") ? raw.split("/").pop() || "" : raw;
}

function getChildNodes(node) {
  const children = node.children || node.operands || node.args;
  return Array.isArray(children) ? children : [];
}

function walkReferences(current, refs, seen) {
  if (!current || typeof current !== "object") return;
  const type = current.node_type || current.type || "";
  if (type === "XPATH" || type === "field_ref") {
    const bare = readFieldReferenceId(current);
    if (bare && !seen.has(bare)) {
      seen.add(bare);
      refs.push(bare);
    }
    return;
  }
  for (const child of getChildNodes(current)) {
    walkReferences(child, refs, seen);
  }
}

export function extractFieldReferences(node) {
  const refs = [];
  walkReferences(node, refs, new Set());
  return refs;
}

export function validateVisibilityCondition(node, knownFieldIds = []) {
  const known = new Set(
    Array.from(knownFieldIds, (id) => String(id).trim()).filter(Boolean)
  );
  const unresolvedFields = extractFieldReferences(node).filter(
    (id) => !known.has(id)
  );
  const diagnostics = unresolvedFields.map((fieldId) => ({
    ruleType: "Visibility",
    fieldId,
    message: `Visibility condition references unknown field '${fieldId}'.`,
  }));
  return {
    valid: unresolvedFields.length === 0,
    unresolvedFields,
    diagnostics,
  };
}

function collectRuleDependencies(rule) {
  const deps = new Set();
  if (Array.isArray(rule.dependencies)) {
    for (const d of rule.dependencies) {
      const trimmed = String(d || "").trim();
      if (trimmed) deps.add(trimmed);
    }
  }
  if (rule.condition) {
    for (const ref of extractFieldReferences(rule.condition)) deps.add(ref);
  }
  return deps;
}

function buildDependencyGraph(rules) {
  const nodes = new Set();
  const dependenciesByNode = new Map();
  const dependentsByNode = new Map();

  function ensureNode(id) {
    if (nodes.has(id)) return;
    nodes.add(id);
    dependenciesByNode.set(id, new Set());
    dependentsByNode.set(id, new Set());
  }

  for (const rule of rules) {
    const target = String(rule?.target_field || rule?.id || "").trim();
    if (!target) continue;
    ensureNode(target);
    for (const dep of collectRuleDependencies(rule)) {
      ensureNode(dep);
      dependenciesByNode.get(target).add(dep);
      dependentsByNode.get(dep).add(target);
    }
  }

  return { nodes, dependenciesByNode, dependentsByNode };
}

function runKahnSort(nodes, dependenciesByNode, dependentsByNode) {
  const inDegree = new Map();
  for (const node of nodes)
    inDegree.set(node, dependenciesByNode.get(node).size);

  const queue = Array.from(nodes)
    .filter((n) => inDegree.get(n) === 0)
    .sort();
  const topologicalOrder = [];

  while (queue.length > 0) {
    const current = queue.shift();
    topologicalOrder.push(current);
    const dependents = Array.from(dependentsByNode.get(current)).sort();
    for (const dep of dependents) {
      const nextDeg = (inDegree.get(dep) ?? 0) - 1;
      inDegree.set(dep, nextDeg);
      if (nextDeg === 0) {
        queue.push(dep);
        queue.sort();
      }
    }
  }

  return { topologicalOrder, inDegree };
}

function findCycleFromNode(start, cyclicNodes, dependenciesByNode) {
  const visited = new Set();
  const stack = [];
  const stackIndex = new Map();

  function dfs(curr) {
    visited.add(curr);
    stackIndex.set(curr, stack.length);
    stack.push(curr);

    const deps = Array.from(dependenciesByNode.get(curr) || []).sort();
    for (const next of deps) {
      if (!cyclicNodes.has(next)) continue;
      if (stackIndex.has(next)) {
        return [...stack.slice(stackIndex.get(next)), next];
      }
      if (!visited.has(next)) {
        const found = dfs(next);
        if (found) return found;
      }
    }

    stack.pop();
    stackIndex.delete(curr);
    return null;
  }

  return dfs(start);
}

function canonicalizeCycle(cycle) {
  const core = cycle.slice(0, -1);
  const minNode = [...core].sort()[0];
  const minIdx = core.indexOf(minNode);
  return [...core.slice(minIdx), ...core.slice(0, minIdx), minNode].join(
    " -> "
  );
}

export function detectRuleCycles(rules = []) {
  const { nodes, dependenciesByNode, dependentsByNode } =
    buildDependencyGraph(rules);
  const { topologicalOrder, inDegree } = runKahnSort(
    nodes,
    dependenciesByNode,
    dependentsByNode
  );

  if (topologicalOrder.length === nodes.size) {
    return { hasCycles: false, cycles: [], topologicalOrder };
  }

  const cyclicNodes = new Set(
    Array.from(nodes).filter((n) => (inDegree.get(n) ?? 0) > 0)
  );
  const reported = new Set();
  const cycles = [];

  for (const node of Array.from(cyclicNodes).sort()) {
    const cycle = findCycleFromNode(node, cyclicNodes, dependenciesByNode);
    if (!cycle) continue;
    const sig = canonicalizeCycle(cycle);
    if (!reported.has(sig)) {
      reported.add(sig);
      cycles.push(`Cycle detected: ${sig}`);
    }
  }

  return { hasCycles: true, cycles, topologicalOrder };
}

export function evaluateDerivedFieldsWith(
  derivedRules,
  context,
  currentIndices,
  evaluateFn
) {
  const dag = detectRuleCycles(derivedRules);
  if (dag.hasCycles) {
    return {
      values: { ...context },
      topologicalOrder: dag.topologicalOrder,
      cycles: dag.cycles,
      valid: false,
    };
  }
  const ruleByTarget = new Map();
  for (const rule of derivedRules) {
    if (rule?.target_field) ruleByTarget.set(rule.target_field, rule);
  }
  const nextValues = { ...context };
  for (const fieldId of dag.topologicalOrder) {
    const rule = ruleByTarget.get(fieldId);
    if (rule && rule.condition) {
      nextValues[fieldId] = evaluateFn(
        rule.condition,
        nextValues,
        currentIndices
      );
    }
  }
  return {
    values: nextValues,
    topologicalOrder: dag.topologicalOrder,
    cycles: [],
    valid: true,
  };
}
