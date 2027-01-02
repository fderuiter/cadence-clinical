using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class WorkflowSecurityValidatorServiceTests : IDisposable
{
    private const string ValidCheckoutSha = "3d3c42e5aac5ba805825da76410c181273ba90b1"; // pragma: allowlist secret
    private const string ValidSetupNodeSha = "949feb2413d6458794dcd2491c4babbbce0c15c1"; // pragma: allowlist secret
    private const string ValidGithubScriptSha = "3a2844b7e9c422d3c10d287c895573f7108da1b3"; // pragma: allowlist secret
    private const string ValidDockerDigest = "8b91ad9fee480dd9c050dd82285299bd6922db2a7cf19afb00fdb936ec561ce5"; // pragma: allowlist secret

    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "workflow-security-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ValidateWorkflowSecurity_Passes_OnLiveRepositoryWorkflows()
    {
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: RepoRoot()).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_FailsClosed_WhenNoWorkflowOrActionFilesExist()
    {
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData(".evil/repo@main")]
    [InlineData(".evil/repo@3d3c42e5aac5ba805825da76410c181273ba90b1 # v1")]
    [InlineData("..evil/repo@3d3c42e5aac5ba805825da76410c181273ba90b1 # v1")]
    public void ValidateWorkflowSecurity_RejectsDotPrefixedExternalActions(string actionRef)
    {
        Write(".github/workflows/ci.yml", $$"""
            name: CI
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: {{actionRef}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AllowsRelativeLocalPaths_AndRejectsLocalPathWithRef()
    {
        Write(".github/workflows/ci.yml", $$"""
            name: CI
            on: push
            permissions:
              contents: read
            jobs:
              local-steps:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: ./.github/actions/local-setup
                  - uses: ../shared-actions/lint
              reusable:
                uses: ./.github/workflows/reusable.yml
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);

        Write(".github/workflows/bad-local.yml", """
            name: Bad Local
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: ./.github/actions/local-setup@main
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData("docker://alpine:latest")]
    [InlineData("docker://alpine:3d3c42e5aac5ba805825da76410c181273ba90b1 # v3")]
    [InlineData("docker://alpine@3d3c42e5aac5ba805825da76410c181273ba90b1 # v3")]
    [InlineData("docker://alpine@sha256:3d3c42e5aac5ba805825da76410c181273ba90b1 # v3")]
    public void ValidateWorkflowSecurity_RejectsInvalidAndFortyHexDockerTags(string dockerUses)
    {
        Write(".github/workflows/docker.yml", $$"""
            name: Docker Check
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: {{dockerUses}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AcceptsValidSha256DockerReferences()
    {
        Write(".github/workflows/docker.yml", $$"""
            name: Docker Check
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: docker://alpine:3.20@sha256:{{ValidDockerDigest}}
            """);
        Write(".github/actions/container-step/action.yml", $$"""
            name: Container Step
            description: Runs pinned container image
            runs:
              using: "docker"
              image: "docker://ghcr.io/cadence/scanner:1.0@sha256:{{ValidDockerDigest}}"
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Theory]
    [InlineData("action.yml", "actions/setup-node@v7")]
    [InlineData("action.yaml", "actions/setup-node@949feb2413d6458794dcd2491c4babbbce0c15c1")]
    public void ValidateWorkflowSecurity_RejectsUnpinnedOrUncommentedCompositeActions(string fileName, string stepUses)
    {
        Write($".github/actions/setup/{fileName}", $$"""
            name: Setup Composite
            description: Composite action fixture
            runs:
              using: "composite"
              steps:
                - name: Setup Node
                  uses: {{stepUses}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AcceptsPinnedCompositeActionWithPersistCredentialsFalse()
    {
        Write(".github/actions/setup/action.yaml", $$"""
            name: Setup Composite
            description: Composite action fixture
            runs:
              using: "composite"
              steps:
                - name: Check out
                  uses: actions/checkout@{{ValidCheckoutSha}} # v7
                  with:
                    persist-credentials: false
                - name: Setup Node
                  uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("with:\n          fetch-depth: 0")]
    [InlineData("with:\n          persist-credentials: true")]
    public void ValidateWorkflowSecurity_RejectsPersistedCheckoutCredentials_InWorkflowsAndCompositeActions(string withBlock)
    {
        Write(".github/workflows/checkout.yml", $$"""
            name: Checkout Check
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Check out
                    uses: actions/checkout@{{ValidCheckoutSha}} # v7
                    {{withBlock}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        File.Delete(Path.Combine(_root, ".github", "workflows", "checkout.yml"));
        Write(".github/actions/checkout-composite/action.yml", $$"""
            name: Composite Checkout
            description: Composite checkout fixture
            runs:
              using: "composite"
              steps:
                - name: Check out
                  uses: actions/checkout@{{ValidCheckoutSha}} # v7
                  {{withBlock}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsMissingOrUnscopedWritePermissions()
    {
        // 1. Missing top-level permissions
        Write(".github/workflows/no-perms.yml", $$"""
            name: Missing Permissions
            on: push
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Top-level write permission
        Write(".github/workflows/no-perms.yml", $$"""
            name: Broad Top-Level Write
            on: push
            permissions:
              contents: write
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Job-level write-all
        Write(".github/workflows/no-perms.yml", $$"""
            name: Write All Job
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions: write-all
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 4. contents: write on pull_request job
        Write(".github/workflows/no-perms.yml", $$"""
            name: PR Contents Write
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              automerge:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: write
                  pull-requests: write
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_EnforcesBotActorGatingAndIssuesOnlyScopeOnIssueComment()
    {
        // Ungated issue_comment job with write permissions fails
        Write(".github/workflows/comment.yml", $$"""
            name: Ungated Comment Bot
            on:
              issue_comment:
                types: [created]
            permissions:
              contents: read
            jobs:
              sanitize:
                if: github.event.issue.pull_request && contains(github.event.comment.body, '[CI/CD Fix Attempt ')
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  issues: write
                steps:
                  - uses: actions/github-script@{{ValidGithubScriptSha}} # v9
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // Gated issue_comment job that still requests pull-requests: write fails
        Write(".github/workflows/comment.yml", $$"""
            name: Over-privileged Comment Bot
            on:
              issue_comment:
                types: [created]
            permissions:
              contents: read
            jobs:
              sanitize:
                if: >-
                  github.event.issue.pull_request != null &&
                  github.event.comment.user.type == 'Bot' &&
                  github.event.comment.user.login == 'github-actions[bot]'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  issues: write
                  pull-requests: write
                steps:
                  - uses: actions/github-script@{{ValidGithubScriptSha}} # v9
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // Properly gated issue_comment job with issues: write only passes
        Write(".github/workflows/comment.yml", $$"""
            name: Least-Privilege Comment Bot
            on:
              issue_comment:
                types: [created]
            permissions:
              contents: read
            jobs:
              sanitize:
                if: >-
                  github.event.issue.pull_request != null &&
                  github.event.comment.user.type == 'Bot' &&
                  github.event.comment.user.login == 'github-actions[bot]'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  issues: write
                steps:
                  - uses: actions/github-script@{{ValidGithubScriptSha}} # v9
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsUnguardedWorkflowDispatchOnDeployAttestOrPublishJobs()
    {
        // 1. Standalone workflow_dispatch on a deployment/attestation workflow without ref guard fails
        Write(".github/workflows/deploy.yml", $$"""
            name: Unguarded Deploy
            on:
              workflow_call:
              workflow_dispatch:
            permissions:
              contents: read
            jobs:
              deploy:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                  pages: write
                  id-token: write
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Reusable caller on workflow_dispatch without ref guard fails
        Write(".github/workflows/deploy.yml", """
            name: Unguarded Caller
            on:
              push:
                branches: [main]
              workflow_dispatch:
            permissions:
              contents: read
            jobs:
              call-release:
                if: github.event_name == 'push' || github.event_name == 'workflow_dispatch'
                permissions:
                  contents: write
                  id-token: write
                  attestations: write
                uses: ./.github/workflows/production-pipeline.yml
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Ref-guarded workflow_dispatch caller restricted to main, release/*, and v* passes
        Write(".github/workflows/deploy.yml", """
            name: Ref-Guarded Caller
            on:
              push:
                branches: [main, release/*]
                tags: ["v*"]
              workflow_dispatch:
                inputs:
                  target:
                    description: "Target"
                    type: choice
                    options: [all, release-and-archive]
            permissions:
              contents: read
            jobs:
              call-release:
                if: >-
                  (github.event_name == 'push' || github.event_name == 'workflow_dispatch') &&
                  (github.ref == 'refs/heads/main' || startsWith(github.ref, 'refs/heads/release/') || startsWith(github.ref, 'refs/tags/v'))
                permissions:
                  contents: write
                  packages: write
                  id-token: write
                  attestations: write
                uses: ./.github/workflows/production-pipeline.yml
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);

        // 4. Conjunction-wrapped multi-event condition (including merge_group) with ref-guarded workflow_dispatch passes
        Write(".github/workflows/deploy.yml", """
            name: Multi-Event Container Build
            on:
              push:
                branches: [main, release/*]
                tags: ["v*"]
              pull_request:
              merge_group:
              workflow_dispatch:
            permissions:
              contents: read
            jobs:
              container-security:
                if: >-
                  always() && !cancelled() && (
                    github.event_name == 'push' ||
                    github.event_name == 'merge_group' ||
                    (github.event_name == 'workflow_dispatch' && (
                      github.ref == 'refs/heads/main' ||
                      startsWith(github.ref, 'refs/heads/release/') ||
                      startsWith(github.ref, 'refs/tags/v')
                    )) ||
                    github.event_name == 'pull_request'
                  )
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: docker/build-push-action@c3c9e263c25d99ce0380d002d59b67737d91b0dc # v7.4.0
                    with:
                      load: true
                      push: false
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_EnforcesTypedDispatchInputsAndBlocksDirectRunInterpolation()
    {
        // 1. Free-form string workflow_dispatch input fails
        Write(".github/workflows/dispatch.yml", $$"""
            name: Untyped Dispatch Input
            on:
              workflow_dispatch:
                inputs:
                  tag:
                    description: "Free-form tag"
                    type: string
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Direct ${{ inputs.* }} interpolation inside run: fails even when input is typed choice
        Write(".github/workflows/dispatch.yml", """
            name: Interpolated Dispatch Input
            on:
              workflow_dispatch:
                inputs:
                  target:
                    description: "Target"
                    type: choice
                    options: [all, validate-only]
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Unsafe echo
                    run: echo "${{ inputs.target }}"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Typed choice/boolean inputs passed via env: pass
        Write(".github/workflows/dispatch.yml", """
            name: Safe Dispatch Input
            on:
              workflow_dispatch:
                inputs:
                  target:
                    description: "Target"
                    type: choice
                    options: [all, validate-only]
                  dry_run:
                    description: "Dry run"
                    type: boolean
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Safe echo via env
                    env:
                      TARGET: ${{ inputs.target }}
                      DRY_RUN: ${{ inputs.dry_run }}
                    run: echo "$TARGET $DRY_RUN"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Theory]
    [InlineData("${{ github.head_ref }}")]
    [InlineData("${{ GITHUB.HEAD_REF }}")]
    [InlineData("${{ github.event.pull_request.title }}")]
    [InlineData("${{ GitHub.Event.Pull_Request.Title }}")]
    [InlineData("${{ github.event.pull_request.body }}")]
    [InlineData("${{ github.event.pull_request.head.ref }}")]
    [InlineData("${{ github.event.pull_request.head.label }}")]
    [InlineData("${{ github.event.pull_request.head.repo.default_branch }}")]
    [InlineData("${{ github.event.issue.title }}")]
    [InlineData("${{ github.event.issue.body }}")]
    [InlineData("${{ github.event.comment.body }}")]
    [InlineData("${{ github.event.review.body }}")]
    [InlineData("${{ github.event.review_comment.body }}")]
    [InlineData("${{ github.event.discussion.title }}")]
    [InlineData("${{ github.event.discussion.body }}")]
    [InlineData("${{ github.event.pages.*.page_name }}")]
    [InlineData("${{ github.event.pages[0].page_name }}")]
    [InlineData("${{ github.event.head_commit.message }}")]
    [InlineData("${{ github.event.head_commit.author.email }}")]
    [InlineData("${{ github.event.head_commit.author.name }}")]
    [InlineData("${{ github.event.commits.*.message }}")]
    [InlineData("${{ github.event.commits[0].message }}")]
    [InlineData("${{ github.event.commits[0].author.email }}")]
    [InlineData("${{ github.event.commits[0].author.name }}")]
    [InlineData("${{ github.event.workflow_run.head_branch }}")]
    [InlineData("${{ github.event.workflow_run.head_commit.message }}")]
    [InlineData("${{ github.event.workflow_run.head_commit.author.email }}")]
    [InlineData("${{ github.event.workflow_run.head_commit.author.name }}")]
    [InlineData("${{ github.event.pull_request.title || 'untitled' }}")]
    [InlineData("${{ format('{0}', github.event.pull_request.title) }}")]
    [InlineData("${{ toJSON(github.event.commits[0].message) }}")]
    [InlineData("${{ format('{0}', inputs.target) }}")]
    [InlineData("${{ format('{0}', github.event.inputs.target) }}")]
    [InlineData("${{ inputs['target'] }}")]
    public void ValidateWorkflowSecurity_RejectsUntrustedEventContextAndNestedInputInterpolationInRunScripts(string runExpression)
    {
        Write(".github/workflows/untrusted.yml", $$"""
            name: Untrusted Context
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Unsafe run
                    run: echo "{{runExpression}}"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsUntrustedInterpolationInCompositeActionAndCommentedRunLines()
    {
        // 1. Composite action run: block with untrusted event context fails
        Write(".github/actions/sample/action.yml", """
            name: Sample Action
            runs:
              using: composite
              steps:
                - shell: bash
                  run: echo "${{ github.event.pull_request.title }}"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Composite action run: block with nested inputs.* fails
        Write(".github/actions/sample/action.yml", """
            name: Sample Action
            runs:
              using: composite
              steps:
                - shell: bash
                  run: echo "${{ format('{0}', inputs.target) }}"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Clean composite action passes, while commented line inside workflow run: | with untrusted expression fails
        Write(".github/actions/sample/action.yml", """
            name: Sample Action
            runs:
              using: composite
              steps:
                - shell: bash
                  env:
                    TARGET: ${{ inputs.target }}
                  run: echo "$TARGET"
            """);
        Write(".github/workflows/commented-run.yml", """
            name: Commented Run Interpolation
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Commented untrusted interpolation
                    run: |
                      # PR title: ${{ github.event.pull_request.title }}
                      echo "ok"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AllowsSafeExpressionsStringLiteralsAndEnvBindingsForUntrustedContexts()
    {
        Write(".github/workflows/safe-contexts.yml", """
            name: Safe Contexts
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Safe env bindings and expressions
                    env:
                      HEAD_REF: ${{ github.head_ref }}
                      PR_TITLE: ${{ github.event.pull_request.title }}
                      COMMENT_BODY: ${{ github.event.comment.body }}
                    run: |
                      echo "repo=${{ github.repository }} sha=${{ github.sha }}"
                      echo "pr=${{ github.event.pull_request.number }} fallback=${{ github.event.pull_request.number || '0' }}"
                      echo "literal=${{ 'github.head_ref' }} literal2=${{ 'inputs.target' }} escaped=${{ 'it''s github.event.pull_request.title' }}"
                      echo "$HEAD_REF $PR_TITLE $COMMENT_BODY"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Theory]
    [InlineData("docs/.vitepress/config.mjs", false)]
    [InlineData("docs/.vitepress/README.md", false)]
    [InlineData("docs/SDLC/01_Product_Requirements_Document_PRD.md", false)]
    [InlineData("docs/openapi/execution_openapi.json", false)]
    [InlineData("docs/openapi/README.md", false)]
    [InlineData("docs/schema/README.md", false)]
    [InlineData("docs/api/execution.md", false)]
    [InlineData("docs/CDISC/README.md", false)]
    [InlineData("docs/kernel/CLINICAL_KERNEL_SPECIFICATION.md", false)]
    [InlineData("docs/adr/index.md", false)]
    [InlineData("docs/SRS.md", false)]
    [InlineData("docs/blog/posts.data.mjs", false)]
    [InlineData("AGENTS.md", false)]
    [InlineData("CLAUDE.md", false)]
    [InlineData("SECURITY.md", false)]
    [InlineData(".agents/skills/tdd/SKILL.md", false)]
    [InlineData(".github/pull_request_template.md", false)]
    [InlineData(".github/workflows/ci.yml", false)]
    [InlineData("scripts/setup_wizard.sh", false)]
    [InlineData("docs/migration/phase0/04_scaffold_solution.sh", false)]
    [InlineData("README.md", true)]
    [InlineData("CONTRIBUTING.md", true)]
    [InlineData("docs/CI.md", true)]
    [InlineData("docs/TESTING.md", true)]
    [InlineData("docs/blog/index.md", true)]
    [InlineData("docs/blog/2026-11-19-keeping-cadence-in-one-repository.md", true)]
    [InlineData("docs/agents/domain.md", true)]
    [InlineData("docs/ai/AI_AGENTS.md", true)]
    [InlineData("docs/specs/ecrf_designer_ide_spec.md", true)]
    [InlineData("apps/execution/README.md", true)]
    [InlineData("apps/safety/Schemas/ich-e2b-r3/README.md", true)]
    [InlineData("packages/cli/README.md", true)]
    [InlineData("packages/kernel/src/Cadence.Rules/README.md", true)]
    [InlineData("tests/fixtures/soa/README.md", true)]
    public void CiWorkflowClassifyJob_ClassifiesChangedPathsWithStrictAllowlist(string changedFile, bool expectedSafe)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string classifyScriptPath = Path.Combine(RepoRoot(), "scripts", "ci", "classify-changes.sh");
        File.Exists(classifyScriptPath).Should().BeTrue();

        string workDir = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        string changedFilesPath = Path.Combine(workDir, "changed_files.txt");
        string githubOutputPath = Path.Combine(workDir, "github_output.txt");
        File.WriteAllText(changedFilesPath, changedFile + "\n");
        File.WriteAllText(githubOutputPath, string.Empty);

        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["GITHUB_OUTPUT"] = githubOutputPath;
        psi.Environment["CLASSIFY_CHANGED_FILES_FILE"] = changedFilesPath;
        psi.ArgumentList.Add(classifyScriptPath);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();

        proc.ExitCode.Should().Be(0, $"classify script failed on '{changedFile}': {stderr}");
        string output = File.ReadAllText(githubOutputPath);
        output.Should().Contain($"is_safe={(expectedSafe ? "true" : "false")}",
            $"'{changedFile}' must classify as is_safe={expectedSafe}");
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsForkCheckoutsAndUntrustedHeadRefs()
    {
        // 1. Fork repository checkout is rejected
        Write(".github/workflows/conflict-check.yml", $$$"""
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
            permissions:
              contents: read
            jobs:
              conflict-check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: actions/checkout@{{{ValidCheckoutSha}}} # v7
                    with:
                      persist-credentials: false
                      repository: ${{ github.event.pull_request.head.repo.full_name || github.repository }}
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Untrusted pull_request.head.ref checkout is rejected
        Write(".github/workflows/conflict-check.yml", $$$"""
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
            permissions:
              contents: read
            jobs:
              conflict-check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: actions/checkout@{{{ValidCheckoutSha}}} # v7
                    with:
                      persist-credentials: false
                      ref: ${{ github.event.pull_request.head.ref }}
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Trusted base.ref checkout on GITHUB_REPOSITORY passes
        Write(".github/workflows/conflict-check.yml", $$$"""
            name: Conflict Check
            on:
              pull_request:
                types: [opened, synchronize, reopened, edited]
            permissions:
              contents: read
            jobs:
              conflict-check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - uses: actions/checkout@{{{ValidCheckoutSha}}} # v7
                    with:
                      persist-credentials: false
                      ref: ${{ github.event.pull_request.base.ref }}
                      fetch-depth: 0
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RequiresSameRepoForkGuardOnPullRequestWriteScopes()
    {
        // 1. Unguarded pull-requests: write with mutating gh pr edit fails
        Write(".github/workflows/classify.yml", $$$"""
            name: Classify
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              classify:
                if: github.event_name == 'pull_request'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                  pull-requests: write
                steps:
                  - name: Apply label
                    if: steps.classify.outputs.is_safe == 'true'
                    run: gh pr edit "$PR_NUMBER" --repo "${{ github.repository }}" --add-label "safe-change"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Second unguarded mutating step alongside a guarded step still fails
        Write(".github/workflows/classify.yml", $$$"""
            name: Classify
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              classify:
                if: github.event_name == 'pull_request'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                  pull-requests: write
                steps:
                  - name: Apply label
                    if: steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository
                    run: gh pr edit "$PR_NUMBER" --repo "${{ github.repository }}" --add-label "safe-change"
                  - name: Post comment without fork guard
                    run: gh pr comment "$PR_NUMBER" --body "hi"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. Read-only gh api step + fork-guarded gh pr edit step passes
        Write(".github/workflows/classify.yml", $$$"""
            name: Classify
            on:
              pull_request:
            permissions:
              contents: read
            jobs:
              classify:
                if: github.event_name == 'pull_request'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                  pull-requests: write
                steps:
                  - name: Read changed files
                    run: gh api repos/${{ github.repository }}/pulls/${{ github.event.pull_request.number }}/files
                  - name: Apply label
                    if: steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository
                    run: gh pr edit "$PR_NUMBER" --repo "${{ github.repository }}" --add-label "safe-change"
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsMaskedShellErrorsAndAllowsExpressions()
    {
        // 1. Masked gh pr view error ('|| echo "UNKNOWN"') fails
        Write(".github/workflows/masked.yml", """
            name: Masked
            on: push
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Masked status
                    run: |
                      STATUS=$(gh pr view "$PR_NUMBER" --json mergeable --jq .mergeable 2>/dev/null || echo "UNKNOWN")
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 2. Masked inline command ('|| true') fails
        Write(".github/workflows/masked.yml", """
            name: Masked Inline
            on: push
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Swallow failure
                    run: dotnet test || true
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);

        // 3. GitHub expression fallbacks and conditional tests pass
        Write(".github/workflows/masked.yml", $$$"""
            name: Fail Closed
            on: push
            permissions:
              contents: read
            jobs:
              check:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Scoped check
                    env:
                      BASE_REF: ${{ github.base_ref || 'main' }}
                    run: |
                      echo "Checking ${{ github.event.pull_request.number || '0' }}"
                      if [ "$BASE_REF" = "main" ] || [ "$BASE_REF" = "release/1.0" ]; then
                        echo "Valid target"
                      fi
            """);
        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ConflictCheckWorkflow_FailsClosedOnConflictsAndFetchErrorsViaGitMergeTree()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string conflictWorkflowPath = Path.Combine(RepoRoot(), ".github", "workflows", "conflict-check.yml");
        string raw = File.ReadAllText(conflictWorkflowPath);
        raw.Should().Contain("types: [opened, synchronize, reopened, edited]");
        raw.Should().Contain("merge_group:");
        raw.Should().NotContain("pull-requests:");
        raw.Should().NotContain("head.repo");
        raw.Should().NotContain("gh pr view");

        string mergeTreeScript = ExtractConflictCheckScript(File.ReadAllLines(conflictWorkflowPath));

        string bareOrigin = Directory.CreateDirectory(Path.Combine(_root, "origin.git")).FullName;
        string seedWork = Directory.CreateDirectory(Path.Combine(_root, "seed")).FullName;
        string runnerClone = Path.Combine(_root, "runner");

        RunGit(bareOrigin, "init", "--bare", "--initial-branch=main");
        RunGit(seedWork, "init", "--initial-branch=main");
        RunGit(seedWork, "config", "user.email", "ci@example.invalid");
        RunGit(seedWork, "config", "user.name", "CI Fixture");
        RunGit(seedWork, "remote", "add", "origin", bareOrigin);

        File.WriteAllText(Path.Combine(seedWork, "shared.txt"), "line-1\nline-2\n");
        RunGit(seedWork, "add", "shared.txt");
        RunGit(seedWork, "commit", "-m", "initial");
        RunGit(seedWork, "push", "origin", "main");

        // PR 42: clean change on a separate file
        RunGit(seedWork, "checkout", "-b", "pr-clean", "main");
        File.WriteAllText(Path.Combine(seedWork, "docs.md"), "# Safe change\n");
        RunGit(seedWork, "add", "docs.md");
        RunGit(seedWork, "commit", "-m", "add docs");
        RunGit(seedWork, "push", "origin", "HEAD:refs/pull/42/head");

        // Advance main on shared.txt
        RunGit(seedWork, "checkout", "main");
        File.WriteAllText(Path.Combine(seedWork, "shared.txt"), "main-updated\nline-2\n");
        RunGit(seedWork, "add", "shared.txt");
        RunGit(seedWork, "commit", "-m", "advance main");
        RunGit(seedWork, "push", "origin", "main");

        // PR 43: conflicting edit to shared.txt from initial base
        RunGit(seedWork, "checkout", "-b", "pr-conflict", "HEAD~1");
        File.WriteAllText(Path.Combine(seedWork, "shared.txt"), "fork-conflicting-edit\nline-2\n");
        RunGit(seedWork, "add", "shared.txt");
        RunGit(seedWork, "commit", "-m", "conflicting edit");
        RunGit(seedWork, "push", "origin", "HEAD:refs/pull/43/head");

        RunGit(_root, "clone", "--branch", "main", bareOrigin, runnerClone);

        // 1. Clean PR passes (exit 0)
        var (cleanExit, cleanOut, cleanErr) = RunConflictScript(runnerClone, mergeTreeScript, "main", "42");
        cleanExit.Should().Be(0, $"clean PR should merge cleanly: {cleanOut}\n{cleanErr}");

        // 2. Conflicting PR fails closed (exit 1)
        var (conflictExit, conflictOut, _) = RunConflictScript(runnerClone, mergeTreeScript, "main", "43");
        conflictExit.Should().NotBe(0);
        conflictOut.Should().Contain("::error::");

        // 3. Missing PR ref / fetch error fails closed (exit non-zero)
        var (missingExit, _, _) = RunConflictScript(runnerClone, mergeTreeScript, "main", "999");
        missingExit.Should().NotBe(0);

        // 4. merge_group event validates HEAD against refs/heads/<base> cleanly and fails closed on conflict
        RunGit(runnerClone, "fetch", "origin", "+refs/pull/42/head:refs/remotes/origin/pr/42", "+refs/pull/43/head:refs/remotes/origin/pr/43");
        RunGit(runnerClone, "checkout", "--detach", "refs/remotes/origin/pr/42");
        var (mgCleanExit, mgCleanOut, mgCleanErr) = RunConflictScript(runnerClone, mergeTreeScript, "refs/heads/main", "", "merge_group");
        mgCleanExit.Should().Be(0, $"clean merge_group should pass: {mgCleanOut}\n{mgCleanErr}");

        RunGit(runnerClone, "checkout", "--detach", "refs/remotes/origin/pr/43");
        var (mgConflictExit, mgConflictOut, _) = RunConflictScript(runnerClone, mergeTreeScript, "refs/heads/main", "", "merge_group");
        mgConflictExit.Should().NotBe(0);
        mgConflictOut.Should().Contain("::error::");
    }

    [Fact]
    public void CiWorkflow_EnforcesLeastPrivilegeAndFailsLoudlyOnLabels()
    {
        string ciContent = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        ciContent.Should().NotContain("gh label create", "classify must not recreate repository labels on pull requests");
        ciContent.Should().NotContain("Failed to apply label. Ignoring.", "classify must fail loudly on label errors");
        ciContent.Should().NotContain("check-action-pinning.py", "retired Python pinning script must not be invoked");
        ciContent.Should().NotContain("gh pr merge", "GITHUB_TOKEN automerge must remain retired so merges trigger push workflows");
        ciContent.Should().Contain("if: github.event_name == 'pull_request' || github.event_name == 'merge_group'");
        ciContent.Should().Contain("if: github.event_name == 'pull_request' && steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository");

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: RepoRoot()).Should().Be(0);

        File.Exists(Path.Combine(RepoRoot(), "scripts", "check-action-pinning.py")).Should().BeFalse();
    }

    [Fact]
    public void CiWorkflowClassifyJob_ComputesMergeGroupDiffViaGitAndFailsClosedOnMissingBase()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string repoRoot = RepoRoot();
        string ciPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
        string[] ciLines = File.ReadAllLines(ciPath);
        string classifySection = ExtractClassifyJobSection(ciLines);
        classifySection.Should().Contain("if: github.event_name == 'pull_request' || github.event_name == 'merge_group'")
            .And.Contain("if: github.event_name == 'merge_group'")
            .And.Contain("persist-credentials: false")
            .And.Contain("fetch-depth: 0")
            .And.Contain("bash scripts/ci/classify-changes.sh")
            .And.Contain("if: github.event_name == 'pull_request' && steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository");

        string classifyScript = File.ReadAllText(Path.Combine(repoRoot, "scripts", "ci", "classify-changes.sh"));
        classifyScript.Should().Contain("git diff --name-only \"origin/${BASE_BRANCH}...HEAD\"");
        string originPath = Directory.CreateDirectory(Path.Combine(_root, "classify-origin.git")).FullName;
        string authorPath = Directory.CreateDirectory(Path.Combine(_root, "classify-author")).FullName;
        string mergeQueueClone = Path.Combine(_root, "classify-runner");

        RunGit(originPath, "init", "--bare", "--initial-branch=main");
        RunGit(authorPath, "init", "--initial-branch=main");
        RunGit(authorPath, "config", "user.email", "ci@example.invalid");
        RunGit(authorPath, "config", "user.name", "Classify Fixture");
        RunGit(authorPath, "remote", "add", "origin", originPath);

        CommitFileAndPush(authorPath, "README.md", "# Baseline\n", "seed baseline", "HEAD:refs/heads/main");
        CommitBranchAndPushQueueRef(authorPath, "mg-docs", "docs/CI.md", "# Updated CI docs\n", "refs/gh-readonly-queue/main/pr-1");
        CommitBranchAndPushQueueRef(authorPath, "mg-container", "apps/gateway/src/Program.cs", "// gateway change\n", "refs/gh-readonly-queue/main/pr-2");
        CommitBranchAndPushQueueRef(authorPath, "mg-web", "apps/web/src/App.vue", "<template></template>\n", "refs/gh-readonly-queue/main/pr-3");

        RunGit(_root, "clone", "--branch", "main", originPath, mergeQueueClone);
        RunGit(mergeQueueClone, "fetch", "--no-tags", "origin", "+refs/gh-readonly-queue/main/*:refs/remotes/queue/*");

        // 1. Empty diff against origin/main -> is_safe=false, container_scan=false
        var emptyRun = RunFullClassifyScript(mergeQueueClone, classifyScript, "refs/heads/main");
        emptyRun.ExitCode.Should().Be(0, emptyRun.Stderr);
        emptyRun.Outputs.Should().Contain("is_safe=false").And.Contain("container_scan=false");

        // 2. Safe prose-only merge_group diff -> is_safe=true, container_scan=false
        RunGit(mergeQueueClone, "checkout", "--detach", "refs/remotes/queue/pr-1");
        var docsRun = RunFullClassifyScript(mergeQueueClone, classifyScript, "refs/heads/main");
        docsRun.ExitCode.Should().Be(0, docsRun.Stderr);
        docsRun.Outputs.Should().Contain("is_safe=true").And.Contain("container_scan=false");

        // 3. Container/C# merge_group diff -> is_safe=false, container_scan=true
        RunGit(mergeQueueClone, "checkout", "--detach", "refs/remotes/queue/pr-2");
        var containerRun = RunFullClassifyScript(mergeQueueClone, classifyScript, "refs/heads/main");
        containerRun.ExitCode.Should().Be(0, containerRun.Stderr);
        containerRun.Outputs.Should().Contain("is_safe=false").And.Contain("container_scan=true");

        // 4. Non-container code merge_group diff -> is_safe=false, container_scan=false
        RunGit(mergeQueueClone, "checkout", "--detach", "refs/remotes/queue/pr-3");
        var webRun = RunFullClassifyScript(mergeQueueClone, classifyScript, "refs/heads/main");
        webRun.ExitCode.Should().Be(0, webRun.Stderr);
        webRun.Outputs.Should().Contain("is_safe=false").And.Contain("container_scan=false");

        // 5. Missing base branch fails closed
        var missingBaseRun = RunFullClassifyScript(mergeQueueClone, classifyScript, "refs/heads/nonexistent-branch");
        missingBaseRun.ExitCode.Should().NotBe(0);
    }

    [Theory]
    [InlineData("true", "github.event_name == 'pull_request' && steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository", 1)]
    [InlineData("false", "github.event_name == 'pull_request' && steps.classify.outputs.is_safe == 'true'", 1)]
    [InlineData("false", "github.event_name == 'pull_request' && steps.classify.outputs.is_safe == 'true' && github.event.pull_request.head.repo.full_name == github.repository", 0)]
    public void ValidateWorkflowSecurity_EnforcesClassifyMergeGroupCheckoutAndSameRepoLabelGuards(
        string persistCredentials,
        string applyLabelIf,
        int expectedExitCode)
    {
        Write(".github/workflows/classify-check.yml", $$$"""
            name: Classify Security Check
            on:
              pull_request:
              merge_group:
            permissions:
              contents: read
            jobs:
              classify:
                if: github.event_name == 'pull_request' || github.event_name == 'merge_group'
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                  pull-requests: write
                steps:
                  - name: Check out repository for merge group diff
                    if: github.event_name == 'merge_group'
                    uses: actions/checkout@{{{ValidCheckoutSha}}} # v7
                    with:
                      persist-credentials: {{{persistCredentials}}}
                      fetch-depth: 0
                  - name: Apply label
                    if: {{{applyLabelIf}}}
                    env:
                      GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}
                      PR_NUMBER: ${{ github.event.pull_request && github.event.pull_request.number || '0' }}
                    run: gh pr edit "$PR_NUMBER" --repo "${{ github.repository }}" --add-label "safe-change"
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(expectedExitCode);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsNonReusableJobMissingTimeout_EvenWhenStepSetsTimeout()
    {
        Write(".github/workflows/missing-timeout.yml", $$"""
            name: Missing Timeout
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                permissions:
                  contents: read
                steps:
                  - name: Step with timeout
                    timeout-minutes: 10
                    uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("91")]
    [InlineData("360")]
    [InlineData("10.5")]
    [InlineData("ten")]
    [InlineData("${{ inputs.timeout }}")]
    [InlineData("")]
    public void ValidateWorkflowSecurity_RejectsInvalidOrOutOfRangeJobTimeouts(string timeoutValue)
    {
        Write(".github/workflows/bad-timeout.yml", $$"""
            name: Bad Timeout
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: {{timeoutValue}}
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("65")]
    [InlineData("90")]
    [InlineData("15 # bounded timeout")]
    public void ValidateWorkflowSecurity_AcceptsBoundedJobTimeoutsAndInlineComments(string timeoutValue)
    {
        Write(".github/workflows/valid-timeout.yml", $$"""
            name: Valid Timeout
            on: push
            permissions:
              contents: read
            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: {{timeoutValue}}
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{ValidSetupNodeSha}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AllowsReusableCallerWithoutTimeout_AndRejectsCallerWithTimeout()
    {
        Write(".github/workflows/reusable-caller.yml", """
            name: Reusable Caller
            on: push
            permissions:
              contents: read
            jobs:
              call-build:
                permissions:
                  contents: read
                uses: ./.github/workflows/reusable.yml
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);

        Write(".github/workflows/reusable-caller.yml", """
            name: Reusable Caller With Timeout
            on: push
            permissions:
              contents: read
            jobs:
              call-build:
                timeout-minutes: 10
                permissions:
                  contents: read
                uses: ./.github/workflows/reusable.yml
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsMatrixJobWithUnpartitionedBlockConcurrencyGroup()
    {
        Write(".github/workflows/matrix-block.yml", $$$"""
            name: Matrix Block Concurrency
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 30
                concurrency:
                  group: nightly-scan-${{ github.ref }}
                  cancel-in-progress: false
                strategy:
                  fail-fast: false
                  max-parallel: 4
                  matrix:
                    target: [gateway, designer]
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsMatrixJobWithUnpartitionedScalarConcurrencyGroup()
    {
        Write(".github/workflows/matrix-scalar.yml", $$$"""
            name: Matrix Scalar Concurrency
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 30
                concurrency: my-group-${{ github.ref }}
                strategy:
                  matrix:
                    target: [gateway, designer]
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Fact]
    public void ValidateWorkflowSecurity_RejectsMatrixJobWithUnpartitionedFlowConcurrencyGroup()
    {
        Write(".github/workflows/matrix-flow.yml", $$$"""
            name: Matrix Flow Concurrency
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 30
                concurrency: { group: my-group-${{ github.ref }}, cancel-in-progress: false }
                strategy:
                  matrix:
                    target: [gateway, designer]
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData("nightly-assurance-container-scan-${{ github.ref }}-${{ matrix.target }}")]
    [InlineData("nightly-assurance-container-scan-${{ github.ref }}-${{ matrix['target'] }}")]
    [InlineData("nightly-assurance-container-scan-${{ github.ref }}-${{ toJSON(matrix) }}")]
    public void ValidateWorkflowSecurity_AllowsMatrixJobWithMatrixPartitionedConcurrencyGroup(string groupExpression)
    {
        Write(".github/workflows/matrix-valid.yml", $$$"""
            name: Matrix Partitioned Concurrency
            on: push
            permissions:
              contents: read
            jobs:
              scan:
                runs-on: ubuntu-latest
                timeout-minutes: 30
                concurrency:
                  group: {{{groupExpression}}}
                  cancel-in-progress: false
                strategy:
                  fail-fast: false
                  max-parallel: 6
                  matrix:
                    target: [gateway, designer]
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AllowsNonMatrixJobWithJobLevelConcurrencyGroup()
    {
        Write(".github/workflows/non-matrix-concurrency.yml", $$$"""
            name: Non-Matrix Job Concurrency
            on: push
            permissions:
              contents: read
            jobs:
              annex11-rehearsal:
                runs-on: ubuntu-latest
                timeout-minutes: 65
                concurrency:
                  group: nightly-assurance-annex11-rehearsal-${{ github.ref }}
                  cancel-in-progress: false
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
              sync-adr-register:
                runs-on: ubuntu-latest
                timeout-minutes: 15
                concurrency:
                  group: repo-sync-adr-register-${{ github.ref }}
                  cancel-in-progress: false
                permissions:
                  contents: read
                steps:
                  - uses: actions/setup-node@{{{ValidSetupNodeSha}}} # v7
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Theory]
    [InlineData("npm install -g @google/stitch")]
    [InlineData("npm i -g @google/stitch")]
    [InlineData("npm install --global @google/stitch@latest")]
    [InlineData("npm install -g --ignore-scripts @google/stitch@^0.14.2")]
    [InlineData("npm install -g @google/stitch@~0.14.2")]
    [InlineData("npm install -g @google/stitch@0.14")]
    [InlineData("npm i -g foo@1.2.3 bar")]
    [InlineData("echo hi && npm install -g @google/stitch")]
    [InlineData("npx @google/stitch --version")]
    [InlineData("npx -y @google/stitch@latest --version")]
    [InlineData("npx --yes --package @google/stitch stitch --version")]
    public void ValidateWorkflowSecurity_RejectsUnpinnedGlobalNpmInstallAndNpxInRunScripts(string runCommand)
    {
        Write(".github/workflows/unpinned-cli.yml", $$"""
            name: Unpinned CLI
            on: push
            permissions:
              contents: read
            jobs:
              sync:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Install CLI
                    run: |
                      {{runCommand}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(1);
    }

    [Theory]
    [InlineData("npm install -g @google/stitch@0.14.2")]
    [InlineData("npm i -g --ignore-scripts @google/stitch@0.14.2")]
    [InlineData("npm install --global foo@1.2.3 bar@4.5.6-rc.1")]
    [InlineData("npm install")]
    [InlineData("npx -y @google/stitch@0.14.2 --version")]
    [InlineData("npx --yes -p @google/stitch@0.14.2 stitch --version")]
    [InlineData("npx --no-install eslint .")]
    public void ValidateWorkflowSecurity_AcceptsExactSemverPinnedGlobalNpmInstallAndNpxInRunScripts(string runCommand)
    {
        Write(".github/workflows/pinned-cli.yml", $$"""
            name: Pinned CLI
            on: push
            permissions:
              contents: read
            jobs:
              sync:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Install Pinned CLI
                    run: |
                      {{runCommand}}
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    [Fact]
    public void ValidateWorkflowSecurity_AcceptsTypedNumberWorkflowDispatchInputPassedViaEnv()
    {
        Write(".github/workflows/typed-number-dispatch.yml", """
            name: Typed Number Dispatch
            on:
              workflow_dispatch:
                inputs:
                  pr_number:
                    description: "Pull request number"
                    required: true
                    type: number
            permissions:
              contents: read
            jobs:
              verify:
                runs-on: ubuntu-latest
                timeout-minutes: 10
                permissions:
                  contents: read
                steps:
                  - name: Run with env
                    env:
                      PR_NUMBER: ${{ inputs.pr_number }}
                    run: echo "$PR_NUMBER"
            """);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: _root).Should().Be(0);
    }

    private static string ExtractConflictCheckScript(string[] lines)
    {
        int start = Array.FindIndex(lines, l => l.Trim() == "set -euo pipefail");
        start.Should().BeGreaterThan(0);

        var scriptLines = lines[start..]
            .TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal))
            .Select(l => l.Length >= 10 ? l[10..] : string.Empty);
        return string.Join('\n', scriptLines);
    }

    private static void RunGit(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        proc.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {stderr}");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunConflictScript(
        string workingDir,
        string script,
        string baseRef,
        string prNumber,
        string eventName = "pull_request")
    {
        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["EVENT_NAME"] = eventName;
        psi.Environment["BASE_REF"] = baseRef;
        psi.Environment["PR_NUMBER"] = prNumber;
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(script);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }

    private static string ExtractClassifyJobSection(string[] lines)
    {
        int start = Array.FindIndex(lines, l => l == "  classify:");
        start.Should().BeGreaterThan(0);

        var sectionLines = lines[(start + 1)..]
            .TakeWhile(l => l.Length == 0 || !l.StartsWith("  ", StringComparison.Ordinal) || l.StartsWith("    ", StringComparison.Ordinal));
        return string.Join('\n', sectionLines);
    }

    private static string ExtractFullClassifyStepScript(string[] lines)
    {
        int classifyIdIdx = Array.FindIndex(lines, l => l.Trim() == "id: classify");
        int runIdx = Array.FindIndex(lines, classifyIdIdx, l => l == "        run: |");
        classifyIdIdx.Should().BeGreaterThan(0);
        runIdx.Should().BeGreaterThan(classifyIdIdx);

        var scriptLines = lines[(runIdx + 1)..]
            .TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal))
            .Select(l => l.Length >= 10 ? l[10..] : string.Empty);
        return string.Join('\n', scriptLines);
    }

    private static void CommitBranchAndPushQueueRef(
        string repoDir,
        string branchName,
        string relativeFile,
        string content,
        string targetRef)
    {
        RunGit(repoDir, "checkout", "-b", branchName, "main");
        CommitFileAndPush(repoDir, relativeFile, content, $"change {relativeFile}", $"HEAD:{targetRef}");
    }

    private static void CommitFileAndPush(
        string repoDir,
        string relativeFile,
        string content,
        string message,
        string refspec)
    {
        string fullPath = Path.Combine(repoDir, relativeFile);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
        RunGit(repoDir, "add", relativeFile);
        RunGit(repoDir, "commit", "-m", message);
        RunGit(repoDir, "push", "origin", refspec);
    }

    private static (int ExitCode, string Outputs, string Stderr) RunFullClassifyScript(
        string workingDir,
        string script,
        string baseRef)
    {
        string outputFile = Path.Combine(workingDir, $"gh-output-{Guid.NewGuid():N}.txt");
        File.WriteAllText(outputFile, string.Empty);

        var psi = new ProcessStartInfo("bash")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.Environment["EVENT_NAME"] = "merge_group";
        psi.Environment["BASE_REF"] = baseRef;
        psi.Environment["GITHUB_OUTPUT"] = outputFile;
        psi.ArgumentList.Add("-eo");
        psi.ArgumentList.Add("pipefail");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(script);

        using var proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        string outputs = File.ReadAllText(outputFile);
        File.Delete(outputFile);
        return (proc.ExitCode, outputs, stderr);
    }

    private static string ExtractClassifyLoopFromCiWorkflow(string[] lines)
    {
        int start = Array.FindIndex(lines, l => l.Trim() == "SAFE=true");
        int end = Array.FindIndex(lines, start, l => l.Trim() == "} >> \"$GITHUB_OUTPUT\"");
        start.Should().BeGreaterThan(0);
        end.Should().BeGreaterThan(start);

        var scriptLines = lines[start..(end + 1)]
            .Select(l => l.Length >= 10 ? l[10..] : l.TrimStart());
        return string.Join('\n', scriptLines);
    }

    private void Write(string relativePath, string content)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.Replace("\r\n", "\n") + "\n");
    }

    private static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Cadence.slnx")))
        {
            dir = Directory.GetParent(dir)?.FullName ?? throw new InvalidOperationException("Cadence.slnx not found.");
        }

        return dir;
    }
}
