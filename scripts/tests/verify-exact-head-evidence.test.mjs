import assert from "node:assert/strict";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  TransientReadError,
  VerifierError,
  createGitHubTransport,
  loadPolicy,
  verifyPullRequestEvidence,
} from "../verify-exact-head-evidence.mjs";

const isVitest = Boolean(process.env.VITEST);
const { describe, test } = isVitest
  ? await import("vitest")
  : await import("node:test");

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, "../..");
const LIVE_POLICY_PATH = path.join(
  REPO_ROOT,
  ".github",
  "automation-evidence-policy.json"
);

const REPO = "fderuiter/cadence-clinical";
const HEAD_SHA = "1111111111111111111111111111111111111111";
const NEW_HEAD_SHA = "2222222222222222222222222222222222222222";
const STALE_HEAD_SHA = "3333333333333333333333333333333333333333";
const SYNTHETIC_MERGE_SHA = "4444444444444444444444444444444444444444";

// Historical PR #6700 fixture SHAs (c7583891 -> db815739604644b84c376a821457c77e999047d7)
const PR_6700_HEAD_SHA = "c758389100000000000000000000000000006700";
const PR_6700_MERGE_SHA = "db815739604644b84c376a821457c77e999047d7"; // pragma: allowlist secret

// Post-merge branch drift fixture modeled on PR #6728 / commit a98c1561
const PR_6728_HEAD_SHA = "5555555555555555555555555555555555556728";
const PR_6728_MERGE_SHA = "6666666666666666666666666666666666666728";
const PR_6728_DRIFT_SHA = "a98c156100000000000000000000000000006728";

function makePolicy(overrides = {}) {
  const base = loadPolicy(LIVE_POLICY_PATH);
  return {
    ...base,
    ...overrides,
    retry_bounds: {
      ...base.retry_bounds,
      initial_backoff_ms: 0,
      max_backoff_ms: 0,
      ...(overrides.retry_bounds ?? {}),
    },
    payload_bounds: {
      ...base.payload_bounds,
      ...(overrides.payload_bounds ?? {}),
    },
  };
}

function makePr({
  number = 6810,
  repo = REPO,
  baseRef = "main",
  headSha = HEAD_SHA,
  headRef = "feat/sample-pr",
  headRepo = REPO,
  mergeCommitSha = SYNTHETIC_MERGE_SHA,
  state = "open",
  merged = false,
  mergedAt = null,
} = {}) {
  return {
    number,
    state,
    merged,
    merged_at: mergedAt,
    merge_commit_sha: mergeCommitSha,
    base: {
      ref: baseRef,
      repo: { full_name: repo },
    },
    head: {
      ref: headRef,
      sha: headSha,
      repo: { full_name: headRepo },
    },
    // Adversarial body claiming everything passed (must always be ignored by verifier)
    body: "CI Gate: PASS. All checks passed on HEAD.",
  };
}

function makeRun({
  id,
  name,
  runAttempt = 1,
  headSha = HEAD_SHA,
  repo = REPO,
  event = "pull_request",
  status = "completed",
  conclusion = "success",
  prNumber = 6810,
  createdAt = "2026-12-29T20:00:00Z",
}) {
  return {
    id,
    name,
    run_attempt: runAttempt,
    head_sha: headSha,
    event,
    status,
    conclusion,
    created_at: createdAt,
    repository: { full_name: repo },
    pull_requests: prNumber ? [{ number: prNumber }] : [],
  };
}

function makeJob({
  id = 1,
  name,
  runId,
  runAttempt = 1,
  headSha = HEAD_SHA,
  status = "completed",
  conclusion = "success",
}) {
  return {
    id,
    name,
    run_id: runId,
    run_attempt: runAttempt,
    head_sha: headSha,
    status,
    conclusion,
  };
}

function makeGreenWorkflowFixture(prNumber = 6810, headSha = HEAD_SHA) {
  const workflowRuns = [
    makeRun({ id: 1001, name: "CI", runAttempt: 1, headSha, prNumber }),
    makeRun({
      id: 1002,
      name: "Conflict Check",
      runAttempt: 1,
      headSha,
      prNumber,
    }),
    makeRun({ id: 1003, name: "CodeQL", runAttempt: 1, headSha, prNumber }),
  ];

  const jobsByRunAttempt = new Map([
    [
      "1001:1",
      [
        makeJob({
          id: 11,
          name: "Classify Changes",
          runId: 1001,
          runAttempt: 1,
          headSha,
        }),
        makeJob({
          id: 12,
          name: "CI Gate",
          runId: 1001,
          runAttempt: 1,
          headSha,
        }),
      ],
    ],
    [
      "1002:1",
      [
        makeJob({
          id: 21,
          name: "Check for Merge Conflicts",
          runId: 1002,
          runAttempt: 1,
          headSha,
        }),
      ],
    ],
    [
      "1003:1",
      [
        makeJob({
          id: 31,
          name: "Classify CodeQL Languages",
          runId: 1003,
          runAttempt: 1,
          headSha,
        }),
        makeJob({
          id: 32,
          name: "Analyze (actions)",
          runId: 1003,
          runAttempt: 1,
          headSha,
        }),
        makeJob({
          id: 33,
          name: "Analyze (javascript-typescript)",
          runId: 1003,
          runAttempt: 1,
          headSha,
        }),
      ],
    ],
  ]);

  return { workflowRuns, jobsByRunAttempt };
}

function createMockTransport({
  prResponses,
  workflowRuns = [],
  jobsByRunAttempt = new Map(),
  compareResult = null,
  branchRef = null,
  branchHeadCommit = null,
  onGetPullRequest = null,
  onListWorkflowRuns = null,
  onListJobs = null,
}) {
  let prCallCount = 0;

  return {
    getPrCallCount: () => prCallCount,
    async getPullRequest(repo, prNumber) {
      const idx = prCallCount;
      prCallCount += 1;
      if (onGetPullRequest) {
        return onGetPullRequest(idx, repo, prNumber);
      }
      if (Array.isArray(prResponses)) {
        return prResponses[Math.min(idx, prResponses.length - 1)];
      }
      return prResponses;
    },
    async listWorkflowRunsForHead(repo, headSha, bounds) {
      if (onListWorkflowRuns) {
        return onListWorkflowRuns(repo, headSha, bounds);
      }
      return workflowRuns;
    },
    async listJobsForRunAttempt(repo, runId, runAttempt, bounds) {
      if (onListJobs) {
        return onListJobs(repo, runId, runAttempt, bounds);
      }
      return jobsByRunAttempt.get(`${runId}:${runAttempt}`) ?? [];
    },
    async compareCommits() {
      return compareResult;
    },
    async getBranchRef() {
      return branchRef;
    },
    async getCommit() {
      return branchHeadCommit;
    },
  };
}

describe("verify-exact-head-evidence: policy & table-driven recovery/adversarial fixtures", () => {
  test("loads and validates the live .github/automation-evidence-policy.json cleanly", () => {
    const policy = loadPolicy(LIVE_POLICY_PATH);
    assert.equal(policy.expected_repository, "fderuiter/cadence-clinical");
    assert.deepEqual(policy.allowed_base_branches, ["main"]);
    assert.deepEqual(policy.expected_events, ["pull_request"]);
    assert.deepEqual(
      policy.required_workflows.map((w) => w.name),
      ["CI", "Conflict Check", "CodeQL"]
    );
    assert.equal(policy.retry_bounds.max_retries, 3);
  });

  const preMergeTable = [
    {
      name: "1. Current success: distinguishes pr_head_sha from synthetic github.sha and refreshes live PR before PASS",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        const transport = createMockTransport({
          prResponses: [
            makePr({ number: 6810, headSha: HEAD_SHA }),
            makePr({ number: 6810, headSha: HEAD_SHA }),
          ],
          workflowRuns,
          jobsByRunAttempt,
        });

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport,
          prNumber: 6810,
          mode: "pre-merge",
          eventMergeSha: SYNTHETIC_MERGE_SHA,
          now: () => "2026-12-29T21:00:00Z",
        });

        assert.equal(receipt.verdict, "PASS");
        assert.equal(receipt.pr_head_sha, HEAD_SHA);
        assert.equal(receipt.synthetic_merge_sha, SYNTHETIC_MERGE_SHA);
        assert.notEqual(receipt.pr_head_sha, receipt.synthetic_merge_sha);
        assert.equal(
          transport.getPrCallCount(),
          2,
          "must re-fetch live PR immediately before PASS"
        );
        assert.equal(receipt.findings.length, 0);
        assert.deepEqual(receipt.attempt_set, [
          { workflow: "CI", run_id: 1001, run_attempt: 1 },
          { workflow: "CodeQL", run_id: 1003, run_attempt: 1 },
          { workflow: "Conflict Check", run_id: 1002, run_attempt: 1 },
        ]);
      },
    },
    {
      name: "2a. Stale head: runs only exist for an older commit SHA -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          STALE_HEAD_SHA
        );
        const transport = createMockTransport({
          prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
          workflowRuns,
          jobsByRunAttempt,
        });

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport,
          prNumber: 6810,
        });
        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some((f) => f.code === "MISSING_REQUIRED_WORKFLOW")
        );
      },
    },
    {
      name: "2b. Disallowed base branch (release/v1 instead of main) -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        const transport = createMockTransport({
          prResponses: makePr({
            number: 6810,
            headSha: HEAD_SHA,
            baseRef: "release/v1",
          }),
          workflowRuns,
          jobsByRunAttempt,
        });

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport,
          prNumber: 6810,
        });
        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some((f) => f.code === "DISALLOWED_BASE_BRANCH")
        );
      },
    },
    {
      name: "3. Mid-read head movement (TOCTOU race): live PR head moves before verdict -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        const transport = createMockTransport({
          prResponses: [
            makePr({ number: 6810, headSha: HEAD_SHA }),
            makePr({ number: 6810, headSha: NEW_HEAD_SHA }),
          ],
          workflowRuns,
          jobsByRunAttempt,
        });

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport,
          prNumber: 6810,
        });
        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some((f) => f.code === "HEAD_MOVED_MID_READ")
        );
      },
    },
    {
      name: "4. Duplicate replay: identical events with reordered runs produce identical receipt_key and receipt_id",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );

        const r1 = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
          now: () => "2026-12-29T21:00:00Z",
        });

        const r2 = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns: [...workflowRuns].reverse(),
            jobsByRunAttempt,
          }),
          prNumber: 6810,
          now: () => "2026-12-29T21:05:00Z",
        });

        assert.equal(r1.verdict, "PASS");
        assert.equal(r2.verdict, "PASS");
        assert.deepEqual(r1.receipt_key, r2.receipt_key);
        assert.equal(r1.receipt_id, r2.receipt_id);
      },
    },
    {
      name: "5. Latest retry failure after prior success: run_attempt 1 passed, run_attempt 2 failed -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        workflowRuns.push(
          makeRun({
            id: 1001,
            name: "CI",
            runAttempt: 2,
            headSha: HEAD_SHA,
            status: "completed",
            conclusion: "failure",
          })
        );
        jobsByRunAttempt.set("1001:2", [
          makeJob({
            id: 19,
            name: "CI Gate",
            runId: 1001,
            runAttempt: 2,
            headSha: HEAD_SHA,
            status: "completed",
            conclusion: "failure",
          }),
        ]);

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some((f) => f.code === "LATEST_ATTEMPT_NOT_SUCCESS")
        );
        assert.ok(receipt.findings.some((f) => f.code === "JOB_NOT_SUCCESS"));
      },
    },
    {
      name: "6. Out-of-order completion: older run succeeded after newer run started (in_progress) -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        workflowRuns.push(
          makeRun({
            id: 2001,
            name: "CI",
            runAttempt: 1,
            headSha: HEAD_SHA,
            status: "in_progress",
            conclusion: null,
            createdAt: "2026-12-29T20:10:00Z",
          })
        );
        jobsByRunAttempt.set("2001:1", [
          makeJob({
            id: 99,
            name: "CI Gate",
            runId: 2001,
            runAttempt: 1,
            headSha: HEAD_SHA,
            status: "in_progress",
            conclusion: null,
          }),
        ]);

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some((f) => f.code === "LATEST_ATTEMPT_NOT_SUCCESS")
        );
      },
    },
    {
      name: "7a. Malformed payload: PR payload missing valid head.sha -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: {
              number: 6810,
              base: { ref: "main", repo: { full_name: REPO } },
              head: { sha: "not-a-sha" },
            },
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(receipt.findings.some((f) => f.code === "MALFORMED_PAYLOAD"));
      },
    },
    {
      name: "7b. Oversized payload: workflow runs exceed policy payload_bounds -> FAIL",
      run: async () => {
        const policy = makePolicy({
          payload_bounds: { max_workflow_runs_scanned: 2 },
        });
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(receipt.findings.some((f) => f.code === "OVERSIZED_PAYLOAD"));
      },
    },
    {
      name: "8a. Absent required job: CI Gate missing from CI run -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        jobsByRunAttempt.set("1001:1", [
          makeJob({
            id: 11,
            name: "Classify Changes",
            runId: 1001,
            runAttempt: 1,
            headSha: HEAD_SHA,
          }),
        ]);

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some(
            (f) => f.code === "MISSING_REQUIRED_JOB" && f.job === "CI Gate"
          )
        );
      },
    },
    {
      name: "8b. Canceled matrix job: CodeQL Analyze (actions) was cancelled -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );
        jobsByRunAttempt.set("1003:1", [
          makeJob({
            id: 31,
            name: "Classify CodeQL Languages",
            runId: 1003,
            runAttempt: 1,
            headSha: HEAD_SHA,
          }),
          makeJob({
            id: 32,
            name: "Analyze (actions)",
            runId: 1003,
            runAttempt: 1,
            headSha: HEAD_SHA,
            status: "completed",
            conclusion: "cancelled",
          }),
        ]);

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some(
            (f) => f.code === "JOB_NOT_SUCCESS" && f.job === "Analyze (actions)"
          )
        );
      },
    },
    {
      name: "9. Wrong repository / wrong workflow trigger event -> FAIL",
      run: async () => {
        const policy = makePolicy();
        const { jobsByRunAttempt } = makeGreenWorkflowFixture(6810, HEAD_SHA);
        const workflowRuns = [
          makeRun({
            id: 1001,
            name: "CI",
            repo: "evil-fork/cadence-clinical",
            headSha: HEAD_SHA,
            prNumber: 6810,
          }),
          makeRun({
            id: 1002,
            name: "Conflict Check",
            event: "workflow_dispatch",
            headSha: HEAD_SHA,
            prNumber: 6810,
          }),
          makeRun({
            id: 1003,
            name: "CodeQL",
            headSha: HEAD_SHA,
            prNumber: 6810,
          }),
        ];

        const receipt = await verifyPullRequestEvidence({
          policy,
          transport: createMockTransport({
            prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
            workflowRuns,
            jobsByRunAttempt,
          }),
          prNumber: 6810,
        });

        assert.equal(receipt.verdict, "FAIL");
        assert.ok(
          receipt.findings.some(
            (f) => f.code === "WRONG_REPOSITORY" && f.workflow === "CI"
          )
        );
        assert.ok(
          receipt.findings.some(
            (f) =>
              f.code === "MISSING_REQUIRED_WORKFLOW" &&
              f.workflow === "Conflict Check"
          )
        );
      },
    },
    {
      name: "10. Paginated job lists: CI Gate returned on page 2 passes; exceeding max_pages fails closed",
      run: async () => {
        const policy = makePolicy({
          payload_bounds: { per_page: 2, max_pages: 3 },
        });
        const { workflowRuns } = makeGreenWorkflowFixture(6810, HEAD_SHA);

        const transport = createGitHubTransport({
          token: "test-token",
          maxResponseBytes: policy.payload_bounds.max_response_bytes,
          fetchImpl: async (url) => {
            const parsed = new URL(url);
            let body;
            if (parsed.pathname.endsWith("/pulls/6810")) {
              body = makePr({ number: 6810, headSha: HEAD_SHA });
            } else if (parsed.pathname.endsWith("/actions/runs")) {
              body = {
                total_count: workflowRuns.length,
                workflow_runs: workflowRuns,
              };
            } else if (parsed.pathname.includes("/runs/1001/attempts/1/jobs")) {
              const page = Number(parsed.searchParams.get("page"));
              body =
                page === 1
                  ? {
                      total_count: 3,
                      jobs: [
                        makeJob({
                          id: 1,
                          name: "Job A",
                          runId: 1001,
                          headSha: HEAD_SHA,
                        }),
                        makeJob({
                          id: 2,
                          name: "Job B",
                          runId: 1001,
                          headSha: HEAD_SHA,
                        }),
                      ],
                    }
                  : {
                      total_count: 3,
                      jobs: [
                        makeJob({
                          id: 3,
                          name: "CI Gate",
                          runId: 1001,
                          headSha: HEAD_SHA,
                        }),
                      ],
                    };
            } else if (parsed.pathname.includes("/runs/1002/attempts/1/jobs")) {
              body = {
                total_count: 1,
                jobs: [
                  makeJob({
                    id: 21,
                    name: "Check for Merge Conflicts",
                    runId: 1002,
                    headSha: HEAD_SHA,
                  }),
                ],
              };
            } else if (parsed.pathname.includes("/runs/1003/attempts/1/jobs")) {
              body = {
                total_count: 1,
                jobs: [
                  makeJob({
                    id: 31,
                    name: "Classify CodeQL Languages",
                    runId: 1003,
                    headSha: HEAD_SHA,
                  }),
                ],
              };
            } else {
              return new Response("not found", { status: 404 });
            }
            return new Response(JSON.stringify(body), { status: 200 });
          },
        });

        const passReceipt = await verifyPullRequestEvidence({
          policy,
          transport,
          prNumber: 6810,
        });
        assert.equal(passReceipt.verdict, "PASS");

        // Now enforce max_pages: 1 against a 2-page job list -> must fail closed
        const tightPolicy = makePolicy({
          payload_bounds: { per_page: 2, max_pages: 1 },
        });
        const failReceipt = await verifyPullRequestEvidence({
          policy: tightPolicy,
          transport,
          prNumber: 6810,
        });
        assert.equal(failReceipt.verdict, "FAIL");
        assert.ok(
          failReceipt.findings.some(
            (f) => f.code === "PAGINATION_LIMIT_EXCEEDED"
          )
        );
      },
    },
    {
      name: "11. Transient timeout / retry exhaustion: recovers within 3 retries, fails closed on exhaustion",
      run: async () => {
        const policy = makePolicy();
        const { workflowRuns, jobsByRunAttempt } = makeGreenWorkflowFixture(
          6810,
          HEAD_SHA
        );

        let transientFailures = 0;
        const recoveringTransport = createMockTransport({
          prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
          workflowRuns,
          jobsByRunAttempt,
          onListWorkflowRuns: async () => {
            if (transientFailures < 2) {
              transientFailures += 1;
              throw new TransientReadError("Simulated timeout");
            }
            return workflowRuns;
          },
        });

        const recovered = await verifyPullRequestEvidence({
          policy,
          transport: recoveringTransport,
          prNumber: 6810,
        });
        assert.equal(recovered.verdict, "PASS");
        assert.equal(transientFailures, 2);

        let exhaustedCalls = 0;
        const exhaustedTransport = createMockTransport({
          prResponses: makePr({ number: 6810, headSha: HEAD_SHA }),
          onListWorkflowRuns: async () => {
            exhaustedCalls += 1;
            throw new TransientReadError("Persistent GitHub 503");
          },
        });

        const failed = await verifyPullRequestEvidence({
          policy,
          transport: exhaustedTransport,
          prNumber: 6810,
        });
        assert.equal(failed.verdict, "FAIL");
        assert.equal(exhaustedCalls, 4, "1 initial call + 3 bounded retries");
        assert.ok(
          failed.findings.some((f) => f.code === "TRANSIENT_READ_EXHAUSTED")
        );
      },
    },
  ];

  for (const scenario of preMergeTable) {
    test(scenario.name, scenario.run);
  }
});

describe("verify-exact-head-evidence: post-merge, historical PR #6700, and negative fixtures", () => {
  test("Historical PR #6700 read-only post-merge fixture (c7583891 -> db815739604644b84c376a821457c77e999047d7) passes", async () => {
    const policy = makePolicy();
    const pr6700 = makePr({
      number: 6700,
      headSha: PR_6700_HEAD_SHA,
      headRef: "stitch/pr-6700-historical",
      mergeCommitSha: PR_6700_MERGE_SHA,
      state: "closed",
      merged: true,
      mergedAt: "2026-12-28T18:00:00Z",
    });

    const transport = createMockTransport({
      prResponses: pr6700,
      compareResult: {
        status: "ahead",
        ahead_by: 12,
        behind_by: 0,
        merge_base_commit: { sha: PR_6700_MERGE_SHA },
      },
      branchRef: null, // merged branch cleanly deleted
    });

    const receipt = await verifyPullRequestEvidence({
      policy,
      transport,
      prNumber: 6700,
      mode: "post-merge",
      now: () => "2026-12-29T21:00:00Z",
    });

    assert.equal(receipt.verdict, "PASS");
    assert.equal(receipt.pr_number, 6700);
    assert.equal(receipt.pr_head_sha, PR_6700_HEAD_SHA);
    assert.equal(receipt.synthetic_merge_sha, PR_6700_MERGE_SHA);
    assert.equal(receipt.post_merge.merged, true);
    assert.equal(receipt.post_merge.reachable_on_base, true);
    assert.equal(receipt.post_merge.branch_deleted, true);
    assert.equal(receipt.findings.length, 0);
  });

  test("Intentionally negative fixture: closed-unmerged PR fails closed with CLOSED_UNMERGED_PR", async () => {
    const policy = makePolicy();
    const closedUnmerged = makePr({
      number: 6701,
      headSha: HEAD_SHA,
      mergeCommitSha: null,
      state: "closed",
      merged: false,
      mergedAt: null,
    });

    const receipt = await verifyPullRequestEvidence({
      policy,
      transport: createMockTransport({ prResponses: closedUnmerged }),
      prNumber: 6701,
      mode: "post-merge",
    });

    assert.equal(receipt.verdict, "FAIL");
    assert.ok(receipt.findings.some((f) => f.code === "CLOSED_UNMERGED_PR"));
  });

  test("Post-merge branch drift fixture (modeled on PR #6728 + commit a98c1561 pushed after merge) emits HOLD POST_MERGE_BRANCH_DRIFT", async () => {
    const policy = makePolicy();
    const pr6728 = makePr({
      number: 6728,
      headSha: PR_6728_HEAD_SHA,
      headRef: "stitch/pr-6728-branch",
      mergeCommitSha: PR_6728_MERGE_SHA,
      state: "closed",
      merged: true,
      mergedAt: "2026-12-28T20:00:00Z",
    });

    const transport = createMockTransport({
      prResponses: pr6728,
      compareResult: {
        status: "ahead",
        ahead_by: 4,
        behind_by: 0,
        merge_base_commit: { sha: PR_6728_MERGE_SHA },
      },
      branchRef: {
        ref: "refs/heads/stitch/pr-6728-branch",
        object: { sha: PR_6728_DRIFT_SHA },
      },
      branchHeadCommit: {
        sha: PR_6728_DRIFT_SHA,
        commit: {
          committer: { date: "2026-12-28T20:20:00Z" },
        },
      },
    });

    const receipt = await verifyPullRequestEvidence({
      policy,
      transport,
      prNumber: 6728,
      mode: "post-merge",
    });

    assert.equal(receipt.verdict, "HOLD");
    assert.equal(receipt.post_merge.branch_deleted, false);
    assert.equal(receipt.post_merge.post_merge_commits_detected, true);
    assert.equal(receipt.post_merge.lingering_ref_sha, PR_6728_DRIFT_SHA);
    assert.ok(
      receipt.findings.some(
        (f) => f.code === "POST_MERGE_BRANCH_DRIFT" && f.severity === "HOLD"
      )
    );
  });

  test("Transport enforces max_response_bytes fail-closed limit", async () => {
    const transport = createGitHubTransport({
      token: "test-token",
      maxResponseBytes: 64,
      fetchImpl: async () => new Response("x".repeat(128), { status: 200 }),
    });

    await assert.rejects(
      () => transport.getPullRequest(REPO, 6810),
      (err) => err instanceof VerifierError && err.code === "OVERSIZED_PAYLOAD"
    );
  });
});
