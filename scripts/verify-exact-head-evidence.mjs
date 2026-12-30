#!/usr/bin/env node

import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const SHA40_REGEX = /^[0-9a-f]{40}$/i;
const REPO_SLUG_REGEX = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+$/;
const DEFAULT_POLICY_PATH = ".github/automation-evidence-policy.json";

export class VerifierError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = "VerifierError";
    this.code = code;
    this.details = details;
  }
}

export class TransientReadError extends VerifierError {
  constructor(message, details = {}) {
    super("TRANSIENT_READ_ERROR", message, details);
    this.name = "TransientReadError";
    this.transient = true;
  }
}

export function isValidSha40(value) {
  return typeof value === "string" && SHA40_REGEX.test(value);
}

export function normalizeSha(value) {
  return isValidSha40(value) ? value.toLowerCase() : null;
}

export function isPlainObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

export function validatePolicy(policy) {
  if (!isPlainObject(policy)) {
    throw new VerifierError("INVALID_POLICY", "Policy must be a JSON object.");
  }

  if (
    typeof policy.policy_revision !== "string" ||
    policy.policy_revision.trim().length === 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy is missing a non-empty 'policy_revision'."
    );
  }

  if (
    typeof policy.expected_repository !== "string" ||
    !REPO_SLUG_REGEX.test(policy.expected_repository)
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy is missing a valid 'expected_repository'."
    );
  }

  if (
    !Array.isArray(policy.allowed_base_branches) ||
    policy.allowed_base_branches.length === 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy must declare at least one 'allowed_base_branches' entry."
    );
  }

  if (
    !Array.isArray(policy.expected_events) ||
    policy.expected_events.length === 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy must declare at least one 'expected_events' entry."
    );
  }

  if (
    !Array.isArray(policy.required_workflows) ||
    policy.required_workflows.length === 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy must declare at least one 'required_workflows' entry."
    );
  }

  for (const wf of policy.required_workflows) {
    if (
      !isPlainObject(wf) ||
      typeof wf.name !== "string" ||
      wf.name.trim().length === 0
    ) {
      throw new VerifierError(
        "INVALID_POLICY",
        "Each required workflow must have a non-empty 'name'."
      );
    }
    if (!Array.isArray(wf.required_jobs) || wf.required_jobs.length === 0) {
      throw new VerifierError(
        "INVALID_POLICY",
        `Required workflow '${wf.name}' must declare at least one 'required_jobs' entry.`
      );
    }
  }

  const retry = policy.retry_bounds;
  if (
    !isPlainObject(retry) ||
    !Number.isInteger(retry.max_retries) ||
    retry.max_retries < 0 ||
    retry.max_retries > 10 ||
    !Number.isInteger(retry.initial_backoff_ms) ||
    retry.initial_backoff_ms < 0 ||
    !Number.isInteger(retry.max_backoff_ms) ||
    retry.max_backoff_ms < retry.initial_backoff_ms ||
    typeof retry.backoff_multiplier !== "number" ||
    retry.backoff_multiplier < 1 ||
    !Number.isInteger(retry.request_timeout_ms) ||
    retry.request_timeout_ms <= 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy has invalid 'retry_bounds'."
    );
  }

  const bounds = policy.payload_bounds;
  if (
    !isPlainObject(bounds) ||
    !Number.isInteger(bounds.max_response_bytes) ||
    bounds.max_response_bytes <= 0 ||
    !Number.isInteger(bounds.max_pages) ||
    bounds.max_pages <= 0 ||
    !Number.isInteger(bounds.per_page) ||
    bounds.per_page <= 0 ||
    bounds.per_page > 100 ||
    !Number.isInteger(bounds.max_jobs_per_run) ||
    bounds.max_jobs_per_run <= 0 ||
    !Number.isInteger(bounds.max_workflow_runs_scanned) ||
    bounds.max_workflow_runs_scanned <= 0
  ) {
    throw new VerifierError(
      "INVALID_POLICY",
      "Policy has invalid 'payload_bounds'."
    );
  }

  return policy;
}

export function loadPolicy(policyPath = DEFAULT_POLICY_PATH) {
  const resolved = path.resolve(policyPath);
  let raw;
  try {
    raw = fs.readFileSync(resolved, "utf8");
  } catch (error) {
    throw new VerifierError(
      "INVALID_POLICY",
      `Unable to read policy file '${policyPath}': ${error.message}`
    );
  }

  let parsed;
  try {
    parsed = JSON.parse(raw);
  } catch (error) {
    throw new VerifierError(
      "INVALID_POLICY",
      `Policy file '${policyPath}' is not valid JSON: ${error.message}`
    );
  }

  return validatePolicy(parsed);
}

export function canonicalizeAttemptSet(attemptSet) {
  if (!Array.isArray(attemptSet)) {
    return [];
  }

  return [...attemptSet]
    .map((entry) => ({
      workflow: String(entry.workflow ?? ""),
      run_id: entry.run_id ?? null,
      run_attempt: entry.run_attempt ?? null,
    }))
    .sort((a, b) => {
      if (a.workflow !== b.workflow) {
        return a.workflow < b.workflow ? -1 : 1;
      }
      if ((a.run_id ?? -1) !== (b.run_id ?? -1)) {
        return (a.run_id ?? -1) - (b.run_id ?? -1);
      }
      return (a.run_attempt ?? -1) - (b.run_attempt ?? -1);
    });
}

export function computeReceiptKey({
  repository,
  pr_number,
  head_sha,
  policy_revision,
  attempt_set,
}) {
  const canonicalAttempts = canonicalizeAttemptSet(attempt_set);
  const keyObject = {
    repository: String(repository ?? ""),
    pr_number: Number.isInteger(pr_number) ? pr_number : null,
    head_sha: head_sha ? String(head_sha).toLowerCase() : null,
    policy_revision: String(policy_revision ?? ""),
    attempt_set: canonicalAttempts,
  };
  const canonicalJson = JSON.stringify(keyObject);
  const receiptId = crypto
    .createHash("sha256")
    .update(canonicalJson)
    .digest("hex");
  return {
    receipt_key: keyObject,
    receipt_id: receiptId,
  };
}

export function makeReceipt({
  mode,
  verdict,
  repository,
  prNumber,
  headSha,
  syntheticMergeSha = null,
  baseBranch = null,
  policyRevision,
  attemptSet = [],
  findings = [],
  workflows = [],
  postMerge = null,
  evaluatedAt = new Date().toISOString(),
}) {
  const normalizedHeadSha = normalizeSha(headSha);
  const normalizedSyntheticSha = normalizeSha(syntheticMergeSha);
  const canonicalAttempts = canonicalizeAttemptSet(attemptSet);
  const { receipt_key, receipt_id } = computeReceiptKey({
    repository,
    pr_number: prNumber,
    head_sha: normalizedHeadSha,
    policy_revision: policyRevision,
    attempt_set: canonicalAttempts,
  });

  return {
    schema_version: 1,
    mode,
    verdict,
    receipt_id,
    receipt_key,
    repository,
    pr_number: prNumber,
    base_branch: baseBranch,
    pr_head_sha: normalizedHeadSha,
    synthetic_merge_sha: normalizedSyntheticSha,
    policy_revision: policyRevision,
    attempt_set: canonicalAttempts,
    workflows,
    post_merge: postMerge,
    findings,
    evaluated_at: evaluatedAt,
  };
}

export function validatePullRequestShape(pr, expectedRepo, expectedPrNumber) {
  if (!isPlainObject(pr)) {
    return {
      ok: false,
      code: "MALFORMED_PAYLOAD",
      message: "Pull request payload must be a JSON object.",
    };
  }

  if (!Number.isInteger(pr.number) || pr.number !== expectedPrNumber) {
    return {
      ok: false,
      code: "PR_NUMBER_MISMATCH",
      message: `Expected pull request #${expectedPrNumber}, received #${String(pr.number)}.`,
    };
  }

  const baseRepo = pr.base?.repo?.full_name;
  if (typeof baseRepo !== "string" || baseRepo.length === 0) {
    return {
      ok: false,
      code: "MALFORMED_PAYLOAD",
      message: "Pull request payload is missing 'base.repo.full_name'.",
    };
  }

  if (baseRepo !== expectedRepo) {
    return {
      ok: false,
      code: "WRONG_REPOSITORY",
      message: `Pull request base repository '${baseRepo}' does not match policy expected repository '${expectedRepo}'.`,
    };
  }

  const baseRef = pr.base?.ref;
  if (typeof baseRef !== "string" || baseRef.length === 0) {
    return {
      ok: false,
      code: "MALFORMED_PAYLOAD",
      message: "Pull request payload is missing 'base.ref'.",
    };
  }

  const headSha = normalizeSha(pr.head?.sha);
  if (!headSha) {
    return {
      ok: false,
      code: "MALFORMED_PAYLOAD",
      message:
        "Pull request payload is missing a valid 40-character hexadecimal 'head.sha'.",
    };
  }

  return {
    ok: true,
    baseRepo,
    baseRef,
    headSha,
    headRef: typeof pr.head?.ref === "string" ? pr.head.ref : null,
    headRepo:
      typeof pr.head?.repo?.full_name === "string"
        ? pr.head.repo.full_name
        : null,
    mergeCommitSha: normalizeSha(pr.merge_commit_sha),
    state: typeof pr.state === "string" ? pr.state : null,
    merged: pr.merged === true,
    mergedAt: typeof pr.merged_at === "string" ? pr.merged_at : null,
  };
}

function isRunAssociatedWithPr(run, prNumber, headSha) {
  if (!isPlainObject(run)) {
    return false;
  }

  if (normalizeSha(run.head_sha) !== headSha) {
    return false;
  }

  if (Array.isArray(run.pull_requests) && run.pull_requests.length > 0) {
    return run.pull_requests.some(
      (ref) => isPlainObject(ref) && ref.number === prNumber
    );
  }

  return true;
}

function compareRunsNewestFirst(a, b) {
  const idA = Number.isInteger(a.id) ? a.id : -1;
  const idB = Number.isInteger(b.id) ? b.id : -1;
  if (idA !== idB) {
    return idB - idA;
  }

  const attemptA = Number.isInteger(a.run_attempt) ? a.run_attempt : -1;
  const attemptB = Number.isInteger(b.run_attempt) ? b.run_attempt : -1;
  if (attemptA !== attemptB) {
    return attemptB - attemptA;
  }

  const createdA =
    typeof a.created_at === "string" ? Date.parse(a.created_at) : 0;
  const createdB =
    typeof b.created_at === "string" ? Date.parse(b.created_at) : 0;
  return createdB - createdA;
}

export function selectNewestWorkflowRun(
  workflowRuns,
  { workflowName, expectedRepo, expectedEvents, prNumber, headSha }
) {
  if (!Array.isArray(workflowRuns)) {
    return {
      ok: false,
      code: "MALFORMED_PAYLOAD",
      message: "Workflow runs payload must be an array.",
    };
  }

  const matchingRuns = [];
  const rejectedRuns = [];

  for (const run of workflowRuns) {
    if (!isPlainObject(run)) {
      return {
        ok: false,
        code: "MALFORMED_PAYLOAD",
        message: "Workflow run entry must be an object.",
      };
    }

    if (run.name !== workflowName) {
      continue;
    }

    const runRepo = run.repository?.full_name;
    if (runRepo !== expectedRepo) {
      rejectedRuns.push({
        run_id: run.id ?? null,
        reason: "WRONG_REPOSITORY",
        observed_repository: runRepo ?? null,
      });
      continue;
    }

    if (!expectedEvents.includes(run.event)) {
      rejectedRuns.push({
        run_id: run.id ?? null,
        reason: "WRONG_EVENT",
        observed_event: run.event ?? null,
      });
      continue;
    }

    if (!isRunAssociatedWithPr(run, prNumber, headSha)) {
      rejectedRuns.push({
        run_id: run.id ?? null,
        reason: "STALE_OR_UNRELATED_HEAD",
        observed_head_sha: run.head_sha ?? null,
      });
      continue;
    }

    if (
      !Number.isInteger(run.id) ||
      run.id <= 0 ||
      !Number.isInteger(run.run_attempt) ||
      run.run_attempt <= 0
    ) {
      return {
        ok: false,
        code: "MALFORMED_PAYLOAD",
        message: `Workflow run for '${workflowName}' is missing valid integer 'id' or 'run_attempt'.`,
      };
    }

    matchingRuns.push(run);
  }

  if (matchingRuns.length === 0) {
    const hasWrongRepo = rejectedRuns.some(
      (r) => r.reason === "WRONG_REPOSITORY"
    );
    return {
      ok: false,
      code: hasWrongRepo ? "WRONG_REPOSITORY" : "MISSING_REQUIRED_WORKFLOW",
      message: hasWrongRepo
        ? `Workflow '${workflowName}' runs did not come from expected repository '${expectedRepo}'.`
        : `No applicable '${workflowName}' workflow run found for PR #${prNumber} at exact head SHA ${headSha}.`,
      rejectedRuns,
    };
  }

  matchingRuns.sort(compareRunsNewestFirst);
  const newestRun = matchingRuns[0];
  const sameRunAttempts = matchingRuns.filter((r) => r.id === newestRun.id);
  const highestAttemptRun = sameRunAttempts.sort(
    (a, b) => b.run_attempt - a.run_attempt
  )[0];

  return {
    ok: true,
    run: highestAttemptRun,
    rejectedRuns,
  };
}

export function evaluateWorkflowJobs(workflowSpec, run, jobs) {
  if (!Array.isArray(jobs)) {
    return {
      ok: false,
      findings: [
        {
          code: "MALFORMED_PAYLOAD",
          workflow: workflowSpec.name,
          run_id: run.id,
          run_attempt: run.run_attempt,
          message: `Jobs payload for '${workflowSpec.name}' run ${run.id} attempt ${run.run_attempt} must be an array.`,
        },
      ],
      evaluatedJobs: [],
    };
  }

  const findings = [];
  const jobsByName = new Map();

  for (const job of jobs) {
    if (
      !isPlainObject(job) ||
      typeof job.name !== "string" ||
      job.name.length === 0
    ) {
      findings.push({
        code: "MALFORMED_PAYLOAD",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        message: `Malformed job entry in '${workflowSpec.name}' run ${run.id} attempt ${run.run_attempt}.`,
      });
      continue;
    }

    if (job.run_id !== undefined && job.run_id !== run.id) {
      findings.push({
        code: "WRONG_PRODUCER",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: job.name,
        message: `Job '${job.name}' reported run_id ${String(job.run_id)} instead of ${run.id}.`,
      });
      continue;
    }

    if (job.run_attempt !== undefined && job.run_attempt !== run.run_attempt) {
      findings.push({
        code: "STALE_ATTEMPT_JOB",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: job.name,
        message: `Job '${job.name}' reported run_attempt ${String(job.run_attempt)} instead of newest attempt ${run.run_attempt}.`,
      });
      continue;
    }

    if (
      job.head_sha !== undefined &&
      normalizeSha(job.head_sha) !== normalizeSha(run.head_sha)
    ) {
      findings.push({
        code: "STALE_HEAD_SHA",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: job.name,
        message: `Job '${job.name}' head_sha '${String(job.head_sha)}' does not match run head_sha '${run.head_sha}'.`,
      });
      continue;
    }

    if (jobsByName.has(job.name)) {
      findings.push({
        code: "AMBIGUOUS_JOB_RESULT",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: job.name,
        message: `Duplicate job name '${job.name}' returned in run ${run.id} attempt ${run.run_attempt}.`,
      });
      continue;
    }

    jobsByName.set(job.name, job);
  }

  const evaluatedJobs = [];

  for (const requiredJobName of workflowSpec.required_jobs) {
    const job = jobsByName.get(requiredJobName);
    if (!job) {
      findings.push({
        code: "MISSING_REQUIRED_JOB",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: requiredJobName,
        message: `Required job '${requiredJobName}' is missing from '${workflowSpec.name}' run ${run.id} attempt ${run.run_attempt}.`,
      });
      continue;
    }

    evaluatedJobs.push({
      name: job.name,
      id: job.id ?? null,
      status: job.status ?? null,
      conclusion: job.conclusion ?? null,
      head_sha: normalizeSha(job.head_sha) ?? normalizeSha(run.head_sha),
    });

    if (job.status !== "completed" || job.conclusion !== "success") {
      findings.push({
        code: "JOB_NOT_SUCCESS",
        workflow: workflowSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        job: job.name,
        status: job.status ?? null,
        conclusion: job.conclusion ?? null,
        message: `Required job '${job.name}' in '${workflowSpec.name}' run ${run.id} attempt ${run.run_attempt} is status='${String(job.status)}' conclusion='${String(job.conclusion)}'.`,
      });
    }
  }

  if (
    workflowSpec.matrix_job_prefix &&
    workflowSpec.require_all_present_matrix_jobs_success
  ) {
    const matrixJobs = [...jobsByName.values()]
      .filter((job) => job.name.startsWith(workflowSpec.matrix_job_prefix))
      .sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));

    for (const job of matrixJobs) {
      evaluatedJobs.push({
        name: job.name,
        id: job.id ?? null,
        status: job.status ?? null,
        conclusion: job.conclusion ?? null,
        head_sha: normalizeSha(job.head_sha) ?? normalizeSha(run.head_sha),
      });

      if (job.status !== "completed" || job.conclusion !== "success") {
        findings.push({
          code: "JOB_NOT_SUCCESS",
          workflow: workflowSpec.name,
          run_id: run.id,
          run_attempt: run.run_attempt,
          job: job.name,
          status: job.status ?? null,
          conclusion: job.conclusion ?? null,
          message: `Matrix job '${job.name}' in '${workflowSpec.name}' run ${run.id} attempt ${run.run_attempt} is status='${String(job.status)}' conclusion='${String(job.conclusion)}'.`,
        });
      }
    }
  }

  return {
    ok: findings.length === 0,
    findings,
    evaluatedJobs,
  };
}

export function evaluatePreMergeEvidence({
  policy,
  prNumber,
  prInitial,
  prRefreshed,
  workflowRuns,
  jobsByRunAttempt,
  eventMergeSha = null,
  evaluatedAt = new Date().toISOString(),
}) {
  const validPolicy = validatePolicy(policy);
  const findings = [];
  const attemptSet = [];
  const workflowSummaries = [];

  const prCheck = validatePullRequestShape(
    prInitial,
    validPolicy.expected_repository,
    prNumber
  );
  if (!prCheck.ok) {
    findings.push({ code: prCheck.code, message: prCheck.message });
    return makeReceipt({
      mode: "pre-merge",
      verdict: "FAIL",
      repository: validPolicy.expected_repository,
      prNumber,
      headSha: null,
      syntheticMergeSha: eventMergeSha,
      baseBranch: null,
      policyRevision: validPolicy.policy_revision,
      attemptSet,
      findings,
      workflows: workflowSummaries,
      evaluatedAt,
    });
  }

  const syntheticMergeSha =
    normalizeSha(eventMergeSha) ?? prCheck.mergeCommitSha;

  if (!validPolicy.allowed_base_branches.includes(prCheck.baseRef)) {
    findings.push({
      code: "DISALLOWED_BASE_BRANCH",
      base_branch: prCheck.baseRef,
      allowed_base_branches: validPolicy.allowed_base_branches,
      message: `Pull request #${prNumber} targets disallowed base branch '${prCheck.baseRef}'.`,
    });
  }

  if (prCheck.state !== "open") {
    findings.push({
      code: "PR_NOT_OPEN",
      state: prCheck.state,
      message: `Pre-merge verification requires an open pull request, found state='${String(prCheck.state)}'.`,
    });
  }

  for (const wfSpec of validPolicy.required_workflows) {
    const selection = selectNewestWorkflowRun(workflowRuns, {
      workflowName: wfSpec.name,
      expectedRepo: validPolicy.expected_repository,
      expectedEvents: validPolicy.expected_events,
      prNumber,
      headSha: prCheck.headSha,
    });

    if (!selection.ok) {
      findings.push({
        code: selection.code,
        workflow: wfSpec.name,
        message: selection.message,
      });
      workflowSummaries.push({
        workflow: wfSpec.name,
        status: "missing_or_invalid",
        run_id: null,
        run_attempt: null,
        head_sha: null,
        jobs: [],
      });
      continue;
    }

    const run = selection.run;
    attemptSet.push({
      workflow: wfSpec.name,
      run_id: run.id,
      run_attempt: run.run_attempt,
    });

    if (run.status !== "completed" || run.conclusion !== "success") {
      findings.push({
        code: "LATEST_ATTEMPT_NOT_SUCCESS",
        workflow: wfSpec.name,
        run_id: run.id,
        run_attempt: run.run_attempt,
        status: run.status ?? null,
        conclusion: run.conclusion ?? null,
        message: `Newest attempt (${run.run_attempt}) of '${wfSpec.name}' run ${run.id} is status='${String(run.status)}' conclusion='${String(run.conclusion)}'.`,
      });
    }

    const runKey = `${run.id}:${run.run_attempt}`;
    const jobs =
      jobsByRunAttempt instanceof Map
        ? jobsByRunAttempt.get(runKey)
        : jobsByRunAttempt?.[runKey];
    const jobEval = evaluateWorkflowJobs(wfSpec, run, jobs);
    findings.push(...jobEval.findings);

    workflowSummaries.push({
      workflow: wfSpec.name,
      run_id: run.id,
      run_attempt: run.run_attempt,
      event: run.event,
      head_sha: normalizeSha(run.head_sha),
      status: run.status ?? null,
      conclusion: run.conclusion ?? null,
      jobs: jobEval.evaluatedJobs,
    });
  }

  // Live PR refresh check immediately before emitting PASS (TOCTOU guard)
  if (findings.length === 0) {
    const refreshedCheck = validatePullRequestShape(
      prRefreshed,
      validPolicy.expected_repository,
      prNumber
    );
    if (!refreshedCheck.ok) {
      findings.push({
        code: refreshedCheck.code,
        message: `Live PR refresh validation failed: ${refreshedCheck.message}`,
      });
    } else if (refreshedCheck.headSha !== prCheck.headSha) {
      findings.push({
        code: "HEAD_MOVED_MID_READ",
        initial_head_sha: prCheck.headSha,
        refreshed_head_sha: refreshedCheck.headSha,
        message: `Pull request #${prNumber} head SHA moved mid-read from ${prCheck.headSha} to ${refreshedCheck.headSha}.`,
      });
    } else if (refreshedCheck.baseRef !== prCheck.baseRef) {
      findings.push({
        code: "BASE_MOVED_MID_READ",
        initial_base_branch: prCheck.baseRef,
        refreshed_base_branch: refreshedCheck.baseRef,
        message: `Pull request #${prNumber} base branch moved mid-read from '${prCheck.baseRef}' to '${refreshedCheck.baseRef}'.`,
      });
    } else if (refreshedCheck.state !== "open") {
      findings.push({
        code: "PR_STATE_CHANGED_MID_READ",
        initial_state: prCheck.state,
        refreshed_state: refreshedCheck.state,
        message: `Pull request #${prNumber} state changed mid-read from '${prCheck.state}' to '${String(refreshedCheck.state)}'.`,
      });
    }
  }

  return makeReceipt({
    mode: "pre-merge",
    verdict: findings.length === 0 ? "PASS" : "FAIL",
    repository: validPolicy.expected_repository,
    prNumber,
    headSha: prCheck.headSha,
    syntheticMergeSha,
    baseBranch: prCheck.baseRef,
    policyRevision: validPolicy.policy_revision,
    attemptSet,
    findings,
    workflows: workflowSummaries,
    evaluatedAt,
  });
}

export function evaluatePostMergeEvidence({
  policy,
  prNumber,
  pr,
  compareResult,
  branchRef = null,
  branchHeadCommit = null,
  evaluatedAt = new Date().toISOString(),
}) {
  const validPolicy = validatePolicy(policy);
  const findings = [];

  const prCheck = validatePullRequestShape(
    pr,
    validPolicy.expected_repository,
    prNumber
  );
  if (!prCheck.ok) {
    findings.push({ code: prCheck.code, message: prCheck.message });
    return makeReceipt({
      mode: "post-merge",
      verdict: "FAIL",
      repository: validPolicy.expected_repository,
      prNumber,
      headSha: null,
      syntheticMergeSha: null,
      baseBranch: null,
      policyRevision: validPolicy.policy_revision,
      attemptSet: [],
      findings,
      evaluatedAt,
    });
  }

  if (!validPolicy.allowed_base_branches.includes(prCheck.baseRef)) {
    findings.push({
      code: "DISALLOWED_BASE_BRANCH",
      base_branch: prCheck.baseRef,
      message: `Pull request #${prNumber} targeted disallowed base branch '${prCheck.baseRef}'.`,
    });
  }

  if (!prCheck.merged || !prCheck.mergeCommitSha) {
    findings.push({
      code: "CLOSED_UNMERGED_PR",
      state: prCheck.state,
      merged: prCheck.merged,
      merge_commit_sha: prCheck.mergeCommitSha,
      message: `Pull request #${prNumber} is not merged (state='${String(prCheck.state)}', merged=${String(prCheck.merged)}).`,
    });

    return makeReceipt({
      mode: "post-merge",
      verdict: "FAIL",
      repository: validPolicy.expected_repository,
      prNumber,
      headSha: prCheck.headSha,
      syntheticMergeSha: prCheck.mergeCommitSha,
      baseBranch: prCheck.baseRef,
      policyRevision: validPolicy.policy_revision,
      attemptSet: [],
      findings,
      postMerge: {
        merged: prCheck.merged,
        merged_at: prCheck.mergedAt,
        merge_commit_sha: prCheck.mergeCommitSha,
        reachable_on_base: false,
        branch_deleted: null,
        post_merge_commits_detected: false,
      },
      evaluatedAt,
    });
  }

  // Verify ancestry reachability: compare(base=merge_commit_sha, head=baseRef)
  // merge_commit_sha is an ancestor of main iff behind_by === 0 and status in ('ahead', 'identical')
  // and merge_base_commit.sha === merge_commit_sha.
  let reachableOnBase = false;
  if (!isPlainObject(compareResult)) {
    findings.push({
      code: "MALFORMED_PAYLOAD",
      message: "Compare API payload must be a JSON object.",
    });
  } else {
    const status = compareResult.status;
    const behindBy = compareResult.behind_by;
    const mergeBaseSha = normalizeSha(compareResult.merge_base_commit?.sha);
    reachableOnBase =
      (status === "ahead" || status === "identical") &&
      behindBy === 0 &&
      mergeBaseSha === prCheck.mergeCommitSha;

    if (!reachableOnBase) {
      findings.push({
        code: "MERGE_COMMIT_NOT_REACHABLE_ON_MAIN",
        merge_commit_sha: prCheck.mergeCommitSha,
        compare_status: status ?? null,
        behind_by: behindBy ?? null,
        merge_base_sha: mergeBaseSha,
        message: `Merge commit ${prCheck.mergeCommitSha} is not verified as an ancestor of '${prCheck.baseRef}'.`,
      });
    }
  }

  // Post-merge branch hygiene audit (read-only): flag lingering merged branch or post-merge commits
  const isSameRepoBranch =
    prCheck.headRepo === validPolicy.expected_repository &&
    typeof prCheck.headRef === "string" &&
    prCheck.headRef.length > 0 &&
    !validPolicy.allowed_base_branches.includes(prCheck.headRef);

  let branchDeleted = true;
  let lingeringRefSha = null;
  let postMergeCommitsDetected = false;
  let hasHoldFinding = false;

  if (isSameRepoBranch && branchRef !== null && branchRef !== undefined) {
    branchDeleted = false;
    lingeringRefSha = normalizeSha(branchRef.object?.sha ?? branchRef.sha);
    const shaMovedAfterMerge =
      lingeringRefSha !== null && lingeringRefSha !== prCheck.headSha;
    let commitAfterMergedAt = false;

    if (isPlainObject(branchHeadCommit) && prCheck.mergedAt) {
      const commitDateStr =
        branchHeadCommit.commit?.committer?.date ??
        branchHeadCommit.commit?.author?.date ??
        null;
      if (typeof commitDateStr === "string") {
        const commitTs = Date.parse(commitDateStr);
        const mergedTs = Date.parse(prCheck.mergedAt);
        if (
          !Number.isNaN(commitTs) &&
          !Number.isNaN(mergedTs) &&
          commitTs > mergedTs
        ) {
          commitAfterMergedAt = true;
        }
      }
    }

    postMergeCommitsDetected = shaMovedAfterMerge || commitAfterMergedAt;
    hasHoldFinding = true;

    const findingCode =
      validPolicy.post_merge_branch_hygiene?.finding_code ??
      "POST_MERGE_BRANCH_DRIFT";
    findings.push({
      code: findingCode,
      severity: "HOLD",
      head_ref: prCheck.headRef,
      merged_head_sha: prCheck.headSha,
      current_ref_sha: lingeringRefSha,
      post_merge_commits_detected: postMergeCommitsDetected,
      remediation:
        validPolicy.post_merge_branch_hygiene?.admin_action_note ??
        "Enable GitHub native delete_branch_on_merge and delete the stale merged branch.",
      message: postMergeCommitsDetected
        ? `Merged branch '${prCheck.headRef}' still exists and has post-merge commits (merged head ${prCheck.headSha}, current ref ${String(lingeringRefSha)}).`
        : `Merged branch '${prCheck.headRef}' still exists after merge; enable delete_branch_on_merge to prevent post-merge pushes.`,
    });
  }

  let verdict = "PASS";
  if (findings.some((f) => f.severity !== "HOLD")) {
    verdict = "FAIL";
  } else if (hasHoldFinding) {
    verdict = "HOLD";
  }

  return makeReceipt({
    mode: "post-merge",
    verdict,
    repository: validPolicy.expected_repository,
    prNumber,
    headSha: prCheck.headSha,
    syntheticMergeSha: prCheck.mergeCommitSha,
    baseBranch: prCheck.baseRef,
    policyRevision: validPolicy.policy_revision,
    attemptSet: [],
    findings,
    postMerge: {
      merged: prCheck.merged,
      merged_at: prCheck.mergedAt,
      merge_commit_sha: prCheck.mergeCommitSha,
      reachable_on_base: reachableOnBase,
      branch_deleted: isSameRepoBranch ? branchDeleted : null,
      head_ref: prCheck.headRef,
      lingering_ref_sha: lingeringRefSha,
      post_merge_commits_detected: postMergeCommitsDetected,
    },
    evaluatedAt,
  });
}

export async function withTransientRetry(
  operation,
  retryBounds,
  sleepFn = defaultSleep
) {
  let attempt = 0;
  let lastError;

  while (attempt <= retryBounds.max_retries) {
    try {
      return await operation(attempt);
    } catch (error) {
      lastError = error;
      const isTransient = Boolean(error && error.transient === true);
      if (!isTransient || attempt >= retryBounds.max_retries) {
        if (isTransient) {
          throw new VerifierError(
            "TRANSIENT_READ_EXHAUSTED",
            `Exhausted ${retryBounds.max_retries} transient read retries: ${error.message}`,
            { attempts: attempt + 1 }
          );
        }
        throw error;
      }

      const delay = Math.min(
        retryBounds.max_backoff_ms,
        Math.round(
          retryBounds.initial_backoff_ms *
            Math.pow(retryBounds.backoff_multiplier, attempt)
        )
      );
      await sleepFn(delay);
      attempt += 1;
    }
  }

  throw lastError;
}

function defaultSleep(ms) {
  if (ms <= 0) {
    return Promise.resolve();
  }
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export async function verifyPullRequestEvidence({
  policy,
  transport,
  prNumber,
  mode = "pre-merge",
  eventMergeSha = null,
  sleepFn = defaultSleep,
  now = () => new Date().toISOString(),
}) {
  const validPolicy = validatePolicy(policy);
  const repo = validPolicy.expected_repository;

  if (!Number.isInteger(prNumber) || prNumber <= 0) {
    return makeReceipt({
      mode,
      verdict: "FAIL",
      repository: repo,
      prNumber: null,
      headSha: null,
      syntheticMergeSha: eventMergeSha,
      policyRevision: validPolicy.policy_revision,
      findings: [
        {
          code: "INVALID_PR_NUMBER",
          message: `Invalid PR number: ${String(prNumber)}.`,
        },
      ],
      evaluatedAt: now(),
    });
  }

  if (mode !== "pre-merge" && mode !== "post-merge") {
    return makeReceipt({
      mode: String(mode),
      verdict: "FAIL",
      repository: repo,
      prNumber,
      headSha: null,
      syntheticMergeSha: eventMergeSha,
      policyRevision: validPolicy.policy_revision,
      findings: [
        {
          code: "INVALID_MODE",
          message: `Unsupported mode '${String(mode)}'. Expected 'pre-merge' or 'post-merge'.`,
        },
      ],
      evaluatedAt: now(),
    });
  }

  const runRead = (fn) =>
    withTransientRetry(fn, validPolicy.retry_bounds, sleepFn);

  try {
    const prInitial = await runRead(() =>
      transport.getPullRequest(repo, prNumber)
    );
    const prShape = validatePullRequestShape(prInitial, repo, prNumber);

    if (mode === "post-merge") {
      if (!prShape.ok || !prShape.merged || !prShape.mergeCommitSha) {
        return evaluatePostMergeEvidence({
          policy: validPolicy,
          prNumber,
          pr: prInitial,
          compareResult: null,
          evaluatedAt: now(),
        });
      }

      const compareResult = await runRead(() =>
        transport.compareCommits(repo, prShape.mergeCommitSha, prShape.baseRef)
      );

      let branchRef = null;
      let branchHeadCommit = null;
      const isSameRepoBranch =
        prShape.headRepo === repo &&
        typeof prShape.headRef === "string" &&
        prShape.headRef.length > 0 &&
        !validPolicy.allowed_base_branches.includes(prShape.headRef);

      if (isSameRepoBranch) {
        branchRef = await runRead(() =>
          transport.getBranchRef(repo, prShape.headRef)
        );
        if (branchRef !== null && branchRef !== undefined) {
          const refSha = normalizeSha(branchRef.object?.sha ?? branchRef.sha);
          if (refSha && typeof transport.getCommit === "function") {
            branchHeadCommit = await runRead(() =>
              transport.getCommit(repo, refSha)
            );
          }
        }
      }

      return evaluatePostMergeEvidence({
        policy: validPolicy,
        prNumber,
        pr: prInitial,
        compareResult,
        branchRef,
        branchHeadCommit,
        evaluatedAt: now(),
      });
    }

    if (!prShape.ok) {
      return evaluatePreMergeEvidence({
        policy: validPolicy,
        prNumber,
        prInitial,
        prRefreshed: prInitial,
        workflowRuns: [],
        jobsByRunAttempt: new Map(),
        eventMergeSha,
        evaluatedAt: now(),
      });
    }

    const workflowRuns = await runRead(() =>
      transport.listWorkflowRunsForHead(
        repo,
        prShape.headSha,
        validPolicy.payload_bounds
      )
    );

    if (!Array.isArray(workflowRuns)) {
      throw new VerifierError(
        "MALFORMED_PAYLOAD",
        "Workflow runs response must be an array."
      );
    }

    if (
      workflowRuns.length > validPolicy.payload_bounds.max_workflow_runs_scanned
    ) {
      throw new VerifierError(
        "OVERSIZED_PAYLOAD",
        `Workflow runs count (${workflowRuns.length}) exceeds policy limit (${validPolicy.payload_bounds.max_workflow_runs_scanned}).`
      );
    }

    const jobsByRunAttempt = new Map();
    for (const wfSpec of validPolicy.required_workflows) {
      const selection = selectNewestWorkflowRun(workflowRuns, {
        workflowName: wfSpec.name,
        expectedRepo: repo,
        expectedEvents: validPolicy.expected_events,
        prNumber,
        headSha: prShape.headSha,
      });

      if (selection.ok) {
        const run = selection.run;
        const key = `${run.id}:${run.run_attempt}`;
        if (!jobsByRunAttempt.has(key)) {
          const jobs = await runRead(() =>
            transport.listJobsForRunAttempt(
              repo,
              run.id,
              run.run_attempt,
              validPolicy.payload_bounds
            )
          );
          if (!Array.isArray(jobs)) {
            throw new VerifierError(
              "MALFORMED_PAYLOAD",
              `Jobs response for run ${run.id} attempt ${run.run_attempt} must be an array.`
            );
          }
          if (jobs.length > validPolicy.payload_bounds.max_jobs_per_run) {
            throw new VerifierError(
              "OVERSIZED_PAYLOAD",
              `Job count (${jobs.length}) for run ${run.id} attempt ${run.run_attempt} exceeds policy limit (${validPolicy.payload_bounds.max_jobs_per_run}).`
            );
          }
          jobsByRunAttempt.set(key, jobs);
        }
      }
    }

    // Re-fetch live PR state immediately before emitting any PASS verdict (TOCTOU guard)
    const prRefreshed = await runRead(() =>
      transport.getPullRequest(repo, prNumber)
    );

    return evaluatePreMergeEvidence({
      policy: validPolicy,
      prNumber,
      prInitial,
      prRefreshed,
      workflowRuns,
      jobsByRunAttempt,
      eventMergeSha,
      evaluatedAt: now(),
    });
  } catch (error) {
    const code =
      error instanceof VerifierError ? error.code : "UNEXPECTED_VERIFIER_ERROR";
    return makeReceipt({
      mode,
      verdict: "FAIL",
      repository: repo,
      prNumber,
      headSha: null,
      syntheticMergeSha: eventMergeSha,
      policyRevision: validPolicy.policy_revision,
      findings: [
        {
          code,
          message: error instanceof Error ? error.message : String(error),
        },
      ],
      evaluatedAt: now(),
    });
  }
}

export function createGitHubTransport({
  token,
  apiBaseUrl = "https://api.github.com",
  requestTimeoutMs = 10000,
  maxResponseBytes = 2097152,
  fetchImpl = globalThis.fetch,
}) {
  async function requestJson(url, { allow404 = false } = {}) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), requestTimeoutMs);

    try {
      const headers = {
        Accept: "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": "cadence-exact-head-evidence-verifier",
      };
      if (token) {
        headers.Authorization = `Bearer ${token}`;
      }

      const response = await fetchImpl(url, {
        method: "GET",
        headers,
        signal: controller.signal,
      });

      if (allow404 && response.status === 404) {
        return { status: 404, data: null, headers: response.headers };
      }

      if (response.status === 429 || response.status >= 500) {
        throw new TransientReadError(
          `GitHub API transient HTTP ${response.status} for ${url}`,
          {
            status: response.status,
          }
        );
      }

      if (!response.ok) {
        throw new VerifierError(
          "GITHUB_API_ERROR",
          `GitHub API returned HTTP ${response.status} for ${url}`,
          {
            status: response.status,
          }
        );
      }

      const rawText = await response.text();
      const byteLength = Buffer.byteLength(rawText, "utf8");
      if (byteLength > maxResponseBytes) {
        throw new VerifierError(
          "OVERSIZED_PAYLOAD",
          `GitHub API response (${byteLength} bytes) exceeds limit (${maxResponseBytes} bytes) for ${url}.`
        );
      }

      let parsed;
      try {
        parsed = JSON.parse(rawText);
      } catch (error) {
        throw new VerifierError(
          "MALFORMED_PAYLOAD",
          `Invalid JSON from ${url}: ${error.message}`
        );
      }

      return {
        status: response.status,
        data: parsed,
        headers: response.headers,
      };
    } catch (error) {
      if (error instanceof VerifierError) {
        throw error;
      }
      if (
        error &&
        (error.name === "AbortError" ||
          error.code === "UND_ERR_CONNECT_TIMEOUT")
      ) {
        throw new TransientReadError(
          `GitHub API request timed out after ${requestTimeoutMs}ms for ${url}`
        );
      }
      throw new TransientReadError(
        `GitHub API network error for ${url}: ${error?.message ?? String(error)}`
      );
    } finally {
      clearTimeout(timer);
    }
  }

  async function paginateCollection(initialUrl, itemKey, bounds) {
    const items = [];
    let page = 1;

    while (page <= bounds.max_pages) {
      const sep = initialUrl.includes("?") ? "&" : "?";
      const pageUrl = `${initialUrl}${sep}per_page=${bounds.per_page}&page=${page}`;
      const { data } = await requestJson(pageUrl);

      if (!isPlainObject(data) || !Array.isArray(data[itemKey])) {
        throw new VerifierError(
          "MALFORMED_PAYLOAD",
          `Expected array at '${itemKey}' for ${pageUrl}.`
        );
      }

      items.push(...data[itemKey]);

      if (
        typeof data.total_count === "number" &&
        items.length >= data.total_count
      ) {
        return items;
      }
      if (data[itemKey].length < bounds.per_page) {
        return items;
      }

      page += 1;
    }

    throw new VerifierError(
      "PAGINATION_LIMIT_EXCEEDED",
      `Pagination for ${initialUrl} exceeded policy max_pages (${bounds.max_pages}).`
    );
  }

  return {
    async getPullRequest(repo, prNumber) {
      const { data } = await requestJson(
        `${apiBaseUrl}/repos/${repo}/pulls/${prNumber}`
      );
      return data;
    },

    async listWorkflowRunsForHead(repo, headSha, bounds) {
      return paginateCollection(
        `${apiBaseUrl}/repos/${repo}/actions/runs?head_sha=${encodeURIComponent(headSha)}`,
        "workflow_runs",
        bounds
      );
    },

    async listJobsForRunAttempt(repo, runId, runAttempt, bounds) {
      return paginateCollection(
        `${apiBaseUrl}/repos/${repo}/actions/runs/${runId}/attempts/${runAttempt}/jobs`,
        "jobs",
        bounds
      );
    },

    async compareCommits(repo, baseSha, headRef) {
      const { data } = await requestJson(
        `${apiBaseUrl}/repos/${repo}/compare/${encodeURIComponent(baseSha)}...${encodeURIComponent(headRef)}`
      );
      return data;
    },

    async getBranchRef(repo, branchName) {
      const { data } = await requestJson(
        `${apiBaseUrl}/repos/${repo}/git/ref/heads/${encodeURIComponent(branchName)}`,
        { allow404: true }
      );
      return data;
    },

    async getCommit(repo, sha) {
      const { data } = await requestJson(
        `${apiBaseUrl}/repos/${repo}/commits/${encodeURIComponent(sha)}`
      );
      return data;
    },
  };
}

export function parseCliArgs(argv) {
  const args = {
    repo: null,
    pr: null,
    mode: "pre-merge",
    policy: DEFAULT_POLICY_PATH,
    eventMergeSha: null,
    output: null,
    advisory: false,
  };

  for (let i = 0; i < argv.length; i += 1) {
    const token = argv[i];
    if (token === "--repo" && i + 1 < argv.length) {
      args.repo = argv[++i];
    } else if (token === "--pr" && i + 1 < argv.length) {
      const parsed = Number.parseInt(argv[++i], 10);
      args.pr = Number.isInteger(parsed) && parsed > 0 ? parsed : null;
    } else if (token === "--mode" && i + 1 < argv.length) {
      args.mode = argv[++i];
    } else if (token === "--policy" && i + 1 < argv.length) {
      args.policy = argv[++i];
    } else if (token === "--event-merge-sha" && i + 1 < argv.length) {
      args.eventMergeSha = argv[++i];
    } else if (token === "--output" && i + 1 < argv.length) {
      args.output = argv[++i];
    } else if (token === "--advisory") {
      args.advisory = true;
    } else {
      throw new VerifierError(
        "INVALID_CLI_ARG",
        `Unknown or incomplete CLI argument: '${token}'.`
      );
    }
  }

  return args;
}

export function renderStepSummaryMarkdown(receipt) {
  const lines = [
    `## Exact-Head Evidence Verifier (${receipt.mode})`,
    "",
    `- **Verdict:** \`${receipt.verdict}\``,
    `- **Repository:** \`${receipt.repository}\``,
    `- **PR:** \`#${receipt.pr_number ?? "unknown"}\``,
    `- **Base Branch:** \`${receipt.base_branch ?? "unknown"}\``,
    `- **Authoritative PR Head SHA:** \`${receipt.pr_head_sha ?? "none"}\``,
    `- **Synthetic / Merge SHA:** \`${receipt.synthetic_merge_sha ?? "none"}\``,
    `- **Policy Revision:** \`${receipt.policy_revision}\``,
    `- **Receipt ID:** \`${receipt.receipt_id}\``,
  ];

  if (receipt.findings.length > 0) {
    lines.push("", "### Findings", "");
    for (const finding of receipt.findings) {
      lines.push(`- \`${finding.code}\`: ${finding.message}`);
    }
  }

  lines.push(
    "",
    "<details><summary>Canonical Receipt JSON</summary>",
    "",
    "```json",
    JSON.stringify(receipt, null, 2),
    "```",
    "</details>",
    ""
  );
  return lines.join("\n");
}

async function runCli() {
  const args = parseCliArgs(process.argv.slice(2));
  const policy = loadPolicy(args.policy);

  if (args.repo && args.repo !== policy.expected_repository) {
    const receipt = makeReceipt({
      mode: args.mode,
      verdict: "FAIL",
      repository: args.repo,
      prNumber: args.pr,
      headSha: null,
      syntheticMergeSha: args.eventMergeSha,
      policyRevision: policy.policy_revision,
      findings: [
        {
          code: "WRONG_REPOSITORY",
          message: `CLI --repo '${args.repo}' does not match policy expected_repository '${policy.expected_repository}'.`,
        },
      ],
    });
    process.stdout.write(`${JSON.stringify(receipt, null, 2)}\n`);
    process.exitCode = args.advisory ? 0 : 1;
    return;
  }

  const transport = createGitHubTransport({
    token: process.env.GITHUB_TOKEN || process.env.GH_TOKEN || "",
    requestTimeoutMs: policy.retry_bounds.request_timeout_ms,
    maxResponseBytes: policy.payload_bounds.max_response_bytes,
  });

  const receipt = await verifyPullRequestEvidence({
    policy,
    transport,
    prNumber: args.pr,
    mode: args.mode,
    eventMergeSha: args.eventMergeSha,
  });

  const json = `${JSON.stringify(receipt, null, 2)}\n`;
  process.stdout.write(json);

  if (args.output) {
    fs.writeFileSync(path.resolve(args.output), json, "utf8");
  }

  if (process.env.GITHUB_STEP_SUMMARY) {
    fs.appendFileSync(
      process.env.GITHUB_STEP_SUMMARY,
      renderStepSummaryMarkdown(receipt),
      "utf8"
    );
  }

  if (!args.advisory) {
    if (receipt.verdict === "HOLD") {
      process.exitCode = 2;
    } else if (receipt.verdict !== "PASS") {
      process.exitCode = 1;
    }
  }
}

const isMainModule =
  process.argv[1] &&
  path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);

if (isMainModule) {
  runCli().catch((error) => {
    process.stderr.write(
      `[verify-exact-head-evidence] Fatal error: ${error?.message ?? String(error)}\n`
    );
    process.exitCode = 1;
  });
}
