import fs from "node:fs";
import path from "node:path";
import { Linter } from "eslint";
import vueParser from "vue-eslint-parser";
import * as tsParser from "@typescript-eslint/parser";
import { describe, expect, it } from "vitest";
import {
  noConditionalLiveRegionMountRule,
  noConflictingLiveRegionRule,
  noStatusRoleOnErrorBannerRule,
} from "../../../scripts/eslint/rules/live-region-gates.mjs";
import { LEGACY_CONDITIONAL_LIVE_REGION_PATHS } from "../../../scripts/eslint/allowlists/live-regions.mjs";
import { repoRoot } from "../../../scripts/eslint/shared.mjs";

function lintVueTemplate(
  code,
  filename = path.join(repoRoot, "apps/web/src/views/ExampleClinicalView.vue")
) {
  const linter = new Linter({ configType: "flat", cwd: repoRoot });
  return linter.verify(
    code,
    [
      {
        files: ["**/*.vue"],
        languageOptions: {
          parser: vueParser,
          parserOptions: {
            parser: tsParser,
            ecmaVersion: 2022,
            sourceType: "module",
          },
        },
        plugins: {
          "custom-vue": {
            rules: {
              "no-conflicting-live-region": noConflictingLiveRegionRule,
              "no-status-role-on-error-banner": noStatusRoleOnErrorBannerRule,
              "no-conditional-live-region-mount":
                noConditionalLiveRegionMountRule,
            },
          },
        },
        rules: {
          "custom-vue/no-conflicting-live-region": "error",
          "custom-vue/no-status-role-on-error-banner": "error",
          "custom-vue/no-conditional-live-region-mount": "error",
        },
      },
    ],
    { filename }
  );
}

describe("Live-region Vue AST ESLint gates (WCAG 2.2 SC 4.1.3 / ARIA19 / ARIA22 / F103)", () => {
  it("allows ClinicalLiveRegion and persistent role=status / role=alert host containers", () => {
    const messages = lintVueTemplate(`
      <template>
        <section>
          <ClinicalLiveRegion :message="statusText" politeness="polite" />
          <div role="status" aria-live="polite">
            <p v-if="loading">Loading study records...</p>
          </div>
          <div role="alert" aria-live="assertive">
            <p v-if="errorMessage" class="error-banner">{{ errorMessage }}</p>
          </div>
        </section>
      </template>
    `);
    expect(messages).toEqual([]);
  });

  it("flags role=alert downgraded with aria-live=polite or off and role=status paired with aria-live=assertive", () => {
    const messages = lintVueTemplate(`
      <template>
        <div>
          <div role="alert" aria-live="polite">
            <span v-if="err">{{ err }}</span>
          </div>
          <div role="status" aria-live="assertive">
            <span v-if="msg">{{ msg }}</span>
          </div>
        </div>
      </template>
    `);
    expect(messages.map((m) => m.ruleId)).toEqual([
      "custom-vue/no-conflicting-live-region",
      "custom-vue/no-conflicting-live-region",
    ]);
  });

  it("flags role=status used on validation errors or error banners", () => {
    const messages = lintVueTemplate(`
      <template>
        <div>
          <div id="study-pulse-error" class="pulse-error" role="status">
            <span v-if="error">{{ error }}</span>
          </div>
          <div :id="\`validation-error-\${id}\`" role="status">
            <span v-if="validationError">{{ validationError }}</span>
          </div>
        </div>
      </template>
    `);
    expect(messages.map((m) => m.ruleId)).toEqual([
      "custom-vue/no-status-role-on-error-banner",
      "custom-vue/no-status-role-on-error-banner",
    ]);
  });

  it("flags v-if / v-else-if / v-else attached directly to role=status, role=alert, or aria-live elements", () => {
    const messages = lintVueTemplate(`
      <template>
        <div>
          <p v-if="loading" role="status">Loading...</p>
          <p v-else-if="error" role="alert">{{ error }}</p>
          <div v-if="syncing" aria-live="polite">Syncing...</div>
        </div>
      </template>
    `);
    expect(messages.map((m) => m.ruleId)).toEqual([
      "custom-vue/no-conditional-live-region-mount",
      "custom-vue/no-conditional-live-region-mount",
      "custom-vue/no-conditional-live-region-mount",
    ]);
  });

  it("keeps LEGACY_CONDITIONAL_LIVE_REGION_PATHS sorted, existing on disk, and strictly zero in packages/ui", () => {
    const sorted = [...LEGACY_CONDITIONAL_LIVE_REGION_PATHS].sort();
    expect(LEGACY_CONDITIONAL_LIVE_REGION_PATHS).toEqual(sorted);
    expect(new Set(LEGACY_CONDITIONAL_LIVE_REGION_PATHS).size).toBe(
      LEGACY_CONDITIONAL_LIVE_REGION_PATHS.length
    );

    for (const relPath of LEGACY_CONDITIONAL_LIVE_REGION_PATHS) {
      expect(relPath.startsWith("packages/ui/")).toBe(false);
      expect(fs.existsSync(path.join(repoRoot, relPath))).toBe(true);
    }
  });
});
