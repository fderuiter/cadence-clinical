#!/usr/bin/env bash
set -euo pipefail

: > changed_files.tmp

if [ -n "${CLASSIFY_CHANGED_FILES_FILE:-}" ]; then
  cp "$CLASSIFY_CHANGED_FILES_FILE" changed_files.tmp
elif [ "${EVENT_NAME:-}" = "merge_group" ]; then
  BASE_BRANCH="${BASE_REF#refs/heads/}"
  git fetch --no-tags origin "$BASE_BRANCH"
  git diff --name-only "origin/${BASE_BRANCH}...HEAD" > changed_files.tmp
elif [ "${EVENT_NAME:-}" = "pull_request" ]; then
  gh api "repos/${REPO_FULL_NAME}/pulls/${PR_NUMBER}/files" --paginate --jq '.[] | .filename, (select(has("previous_filename")) | .previous_filename)' > changed_files.tmp
else
  echo "Unsupported classify event: ${EVENT_NAME:-<empty>}" >&2
  exit 1
fi

sort -u changed_files.tmp > changed_files.txt
cat changed_files.txt

if [ ! -s changed_files.txt ]; then
  echo "No changed files detected; failing safe to run all code/docs domains."
  {
    echo "is_safe=false"
    echo "dotnet=true"
    echo "frontend=true"
    echo "docs=true"
    echo "containers=false"
    echo "ci_pipeline=true"
    echo "workflows=true"
    echo "container_scan=false"
    echo 'container_matrix={"include":[]}'
  } >> "$GITHUB_OUTPUT"
  exit 0
fi

SAFE=true
DOTNET=false
FRONTEND=false
DOCS=false
CI_PIPELINE=false
WORKFLOWS=false
CONTAINER_SCAN=false
declare -A SELECTED_TARGETS=()
add_target() {
  SELECTED_TARGETS["$1"]=1
}
add_active_dotnet_targets() {
  add_target "gateway"
  add_target "platform-host"
  add_target "beacon-portal"
  add_target "kernel-api"
}
add_all_active_targets() {
  add_active_dotnet_targets
  add_target "sce-python"
  add_target "sce-r"
}
while IFS= read -r file; do
  if [[ "$file" =~ (^|/)(AGENTS|CLAUDE|SECURITY)\.md$ ]] || \
     [[ "$file" == docs/.vitepress/* ]] || \
     [[ "$file" == docs/SDLC/* ]] || \
     [[ "$file" == docs/openapi/* ]] || \
     [[ "$file" == docs/schema/* ]] || \
     [[ "$file" == docs/api/* ]] || \
     [[ "$file" == docs/CDISC/* ]] || \
     [[ "$file" == docs/kernel/* ]] || \
     [[ "$file" == docs/adr/* ]] || \
     [[ "$file" == .agents/* ]] || \
     [[ "$file" == .github/* ]] || \
     [[ "$file" == scripts/ci/* ]] || \
     [[ "$file" == *.sh ]] || \
     [[ "$file" == *"vulnerability_exclusions_ledger.json" ]] || \
     [[ "$file" == *"validate_vulnerabilities"* ]]; then
    echo "Unsafe file: $file"
    SAFE=false
  elif [[ "$file" =~ ^(README|ARCHITECTURE|CONTEXT|CONTRIBUTING|SUPPORT)\.md$ ]] || \
       [[ "$file" =~ ^(apps|packages|tests)/([A-Za-z0-9][A-Za-z0-9._-]*/)*README\.md$ ]] || \
       [[ "$file" =~ ^docs/(BACKLOG_INSIGHTS_ARCHIVE|CI|COMPETITIVE_ANALYSIS_AND_MARKET_SUPERIORITY|DATA_LIFECYCLE|DOCUMENTATION_INDEX|ENVIRONMENT_VARIABLES|FEATURE_MATRIX|GOALS_AND_PRIORITIES|ISSUE_MANAGEMENT|LOCAL_DEV_ENVIRONMENT|MIGRATION_WORKFLOW|OPERATIONAL_DATABASE|OPERATIONAL_INBOUND_EMAIL|OPERATIONAL_LAB_RANGES|PROJECT_PLAN|PYTHON_REFERENCE_INVENTORY|TESTING|cli)\.md$ ]] || \
       [[ "$file" =~ ^docs/(agents|ai|architecture|blog|components|migration|specs|strategy|ux|web)/([A-Za-z0-9][A-Za-z0-9._-]*/)*[A-Za-z0-9][A-Za-z0-9._-]*\.md$ ]]; then
    echo "Safe prose Markdown file: $file"
  else
    echo "Unsafe file: $file"
    SAFE=false
  fi

  case "$file" in
    .github/workflows/ci.yml|.github/actions/*|scripts/ci/*)
      CI_PIPELINE=true
      WORKFLOWS=true
      ;;
    .github/workflows/*|.github/rulesets/*|.github/dependabot.yml|.github/CODEOWNERS)
      WORKFLOWS=true
      ;;
  esac

  case "$file" in
    apps/web/*|apps/subject-portal/*|packages/ui/*|packages/usdm-schemas/*|packages/demo-fixtures/*|tools/frontend-checks/*|tools/eslint-plugin-cadence/*|tools/generators/*|tools/approved-dependencies.json|package.json|pnpm-lock.yaml|pnpm-workspace.yaml|.npmrc|DESIGN.md|vitest.config.*|eslint.config.*|eslint.frontend.config.*|.dependency-cruiser.frontend.cjs|.prettierrc|.prettierignore|tsconfig*.json|vite.config.*|docs/.vitepress/*|scripts/build-docs.js|scripts/generate-parity-views.mjs|scripts/generate-env-registry.mjs|scripts/stitch-sync.mjs|scripts/verify-exact-head-evidence.mjs|scripts/eslint/*|scripts/eslint-drawer-overlay-guard.mjs|scripts/playwright-*|scripts/vite-*|scripts/tests/*|scripts/check_duplicate_identifiers.js|scripts/setup-git-hooks.js|docs/openapi/*|docs/SDLC/Requirements_Traceability_Matrix.md|docs/SDLC/IQ_OQ_PQ_Execution_Report.md|docs/SDLC/runs/*)
      # The GxP snapshot documents are regenerated from every evidence suite, including Vitest, so a
      # snapshot pull request must run unit-tests or the snapshot comparison sees those tests as not executed.
      FRONTEND=true
      ;;
  esac

  case "$file" in
    docs/*|scripts/build-docs.js|scripts/stage-portal-demos.js|scripts/serve-docs-dist.mjs|scripts/vite-*|packages/demo-fixtures/*)
      DOCS=true
      ;;
  esac

  case "$file" in
    packages/demo-fixtures/demo-seed.json)
      DOTNET=true
      ;;
    apps/web/*|apps/subject-portal/*|packages/ui/*|packages/usdm-schemas/*|packages/demo-fixtures/*)
      ;;
    Cadence.slnx|Directory.Build.props|Directory.Build.targets|Directory.Packages.props|global.json|NuGet.Config|.editorconfig|BannedSymbols.txt|docker/docker-compose.yml|platform/*|products/*|tests/*|baselines/*|tools/*|.config/*|apps/*|packages/*|*.cs|*.csproj|*.sln|*.slnx|*.props|*.targets|*.razor|docs/SDLC/*|docs/adr/*|docs/parity/*|docs/env/*|docs/openapi/*|docs/schema/*)
      DOTNET=true
      ;;
    scripts/check-database-test-results.sh | \
    scripts/check-dotnet-unit-test-results.sh | \
    scripts/claude_session_start.sh | \
    scripts/convert-cdisc-ct-xlsx-to-tsv.mjs | \
    scripts/discover-dotnet-test-projects.sh | \
    scripts/generate-adr-register.mjs | \
    scripts/migrate_service_wizard.ps1 | \
    scripts/migrate_service_wizard.sh | \
    scripts/release-container-targets.json | \
    scripts/resolve_dotnet_env.sh | \
    scripts/run-annex11-recovery-rehearsal.sh | \
    scripts/run-cli.js | \
    scripts/run-dotnet-test-tier.sh | \
    scripts/run-postgres-test-shard.sh | \
    scripts/setup_dotnet_* | \
    scripts/setup_wizard.ps1 | \
    scripts/setup_wizard.sh | \
    scripts/test-check-database-test-results.sh | \
    scripts/test-check-dotnet-unit-test-results.sh | \
    scripts/verify-release-envelope.mjs | \
    scripts/verify-test-extraction-equivalence.sh)
      DOTNET=true
      ;;
  esac

  case "$file" in
    packages/cli/**/*.cs)
      ;;
    docker/Dockerfile.dotnet|docker/sce/python/*|docker/sce/r/*|Dockerfile*|*/Dockerfile*|.dockerignore|.github/workflows/ci.yml|.github/actions/docker-buildx-cached/*|scripts/release-container-targets.json|.config/dotnet-tools.json|Cadence.slnx|global.json|.editorconfig|BannedSymbols.txt|tests/architecture/BannedSymbols.Http.txt|Directory.Build.props|Directory.Build.targets|Directory.Packages.props|NuGet.Config|*.csproj|apps/**/*.cs|packages/**/*.cs|platform/**/*.cs|products/**/*.cs|packages/demo-fixtures/demo-seed.json|apps/intelligence/src/Inference/Suppliers/*.json|apps/intelligence/src/Tasks/Starter/*.evalset.json|packages/ddf/Templates/*.liquid|packages/kernel/src/Cadence.Standards/Seed/*.json|packages/kernel/src/Cadence.Standards/Blocks/*.json|apps/safety/Templates/e2b_r3_icsr.xml.liquid|apps/safety/Schemas/ich-e2b-r3/*.xsd)
      echo "Container/dependency trigger file: $file"
      case "$file" in
        docker/sce/python/*)
          add_target "sce-python"
          ;;
        docker/sce/r/*)
          add_target "sce-r"
          ;;
        packages/demo-fixtures/demo-seed.json)
          add_target "kernel-api"
          ;;
        docker/Dockerfile.dotnet|Dockerfile*|*/Dockerfile*|.config/dotnet-tools.json|Cadence.slnx|global.json|.editorconfig|BannedSymbols.txt|tests/architecture/BannedSymbols.Http.txt|Directory.Build.props|Directory.Build.targets|Directory.Packages.props|NuGet.Config|packages/*)
          add_active_dotnet_targets
          ;;
        platform/host/Cadence.Platform.Host/*)
          add_target "platform-host"
          ;;
        platform/*)
          add_target "platform-host"
          add_target "beacon-portal"
          ;;
        products/beacon/portal/*)
          add_target "beacon-portal"
          ;;
        products/beacon/Cadence.Beacon.Edge.Contracts/*)
          add_target "platform-host"
          add_target "beacon-portal"
          ;;
        products/folio/Cadence.Products.Folio.Ecrf/*)
          add_target "platform-host"
          add_target "kernel-api"
          ;;
        products/*)
          add_target "platform-host"
          ;;
        apps/intelligence/*)
          add_target "kernel-api"
          ;;
        apps/safety/Templates/*|apps/safety/Schemas/ich-e2b-r3/*)
          add_target "platform-host"
          add_target "safety"
          ;;
        apps/*)
          service="${file#apps/}"
          service="${service%%/*}"
          case "$service" in
            gateway|designer|platform-host|etmf|interop|notifications|ctms|safety|tickets|econsent|fileshare|imaging|knowledge|payments|kernel-api)
              add_target "$service"
              ;;
            *)
              echo "App path '$file' has no container image target; skipping container build."
              ;;
          esac
          ;;
        *.csproj)
          add_active_dotnet_targets
          ;;
        *)
          add_all_active_targets
          ;;
      esac
      ;;
  esac
done < changed_files.txt

ORDERED_TARGETS=(
  gateway designer platform-host beacon-portal etmf interop notifications
  ctms safety tickets econsent fileshare imaging knowledge payments
  kernel-api sce-python sce-r
)

MATRIX_ITEMS=()
for target in "${ORDERED_TARGETS[@]}"; do
  if [ "${SELECTED_TARGETS[$target]+isset}" = "isset" ]; then
    case "$target" in
      sce-python)
        MATRIX_ITEMS+=('{"target":"sce-python","context":"docker/sce/python","dockerfile":"docker/sce/python/Dockerfile","app_name":"","build_target":""}')
        ;;
      sce-r)
        MATRIX_ITEMS+=('{"target":"sce-r","context":"docker/sce/r","dockerfile":"docker/sce/r/Dockerfile","app_name":"","build_target":""}')
        ;;
      *)
        MATRIX_ITEMS+=("{\"target\":\"${target}\",\"context\":\".\",\"dockerfile\":\"docker/Dockerfile.dotnet\",\"app_name\":\"${target}\",\"build_target\":\"runtime\"}")
        ;;
    esac
  fi
done

if [ "${#MATRIX_ITEMS[@]}" -gt 0 ]; then
  CONTAINER_SCAN=true
  CONTAINER_MATRIX="$(printf '%s\n' "${MATRIX_ITEMS[@]}" | jq -cs '{include: .}')"
else
  CONTAINER_SCAN=false
  CONTAINER_MATRIX=""
fi

echo "Classified domains: dotnet=${DOTNET}, frontend=${FRONTEND}, docs=${DOCS}, containers=${CONTAINER_SCAN}, ci_pipeline=${CI_PIPELINE}, workflows=${WORKFLOWS}"
echo "Selected container targets (${#MATRIX_ITEMS[@]}): ${CONTAINER_MATRIX:-<none>}"
{
  echo "is_safe=$SAFE"
  echo "dotnet=$DOTNET"
  echo "frontend=$FRONTEND"
  echo "docs=$DOCS"
  echo "containers=$CONTAINER_SCAN"
  echo "ci_pipeline=$CI_PIPELINE"
  echo "workflows=$WORKFLOWS"
  echo "container_scan=$CONTAINER_SCAN"
  echo "container_matrix=$CONTAINER_MATRIX"
} >> "$GITHUB_OUTPUT"
