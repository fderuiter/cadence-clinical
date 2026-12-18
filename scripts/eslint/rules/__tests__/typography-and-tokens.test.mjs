import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../../..");
const uiDir = path.join(repoRoot, "packages/ui");
const webSrcDir = path.join(repoRoot, "apps/web/src");
const portalSrcDir = path.join(repoRoot, "apps/subject-portal/src");

describe("ESLint typography and AI token exclusivity guardrails", () => {
  it("enforces custom-vue/require-tabular-nums across numeric controls, countdowns, badges, KPIs, and CSS overrides via ESLint AST checks", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const violatingVue = await eslint.lintText(
      `<template>
  <div class="synthetic-panel">
    <label for="dose-input">Dose</label>
    <input id="dose-input" v-model.number="dose" type="text" />
    <label for="cohort-select">Cohort</label>
    <select id="cohort-select" v-model.number="cohort">
      <option :value="1">Cohort 1</option>
    </select>
    <ClinicalInput id="VS.SYSBP" v-model="sysbp" label="Systolic BP" type="numeric" :tabular-nums="false" />
    <span class="sla-timer">{{ remainingSeconds }}s</span>
    <span class="badge-unread">{{ unreadCount }}</span>
    <div id="wallet-balance-amount">\${{ balanceAmount.toFixed(2) }}</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalInput } from "ui/components";
const dose = ref(10);
const cohort = ref(1);
const sysbp = ref(120);
const remainingSeconds = ref(42);
const unreadCount = ref(5);
const balanceAmount = ref(125);
</script>
<style scoped>
.synthetic-panel {
  font-variant-numeric: normal;
}
</style>
`,
      {
        filePath: path.join(
          webSrcDir,
          "views/__SyntheticTabularViolations.vue"
        ),
      }
    );

    const violationMessages = violatingVue[0].messages.filter(
      (m) => m.ruleId === "custom-vue/require-tabular-nums"
    );
    expect(violationMessages.length).toBeGreaterThanOrEqual(7);

    const violatingJs = await eslint.lintText(
      `export function buildStyle() {
  return "font-variant-numeric: normal; color: inherit;";
}
`,
      {
        filePath: path.join(
          portalSrcDir,
          "widgets/__syntheticTabularViolation.js"
        ),
      }
    );
    expect(
      violatingJs[0].messages.some(
        (m) => m.ruleId === "custom-vue/require-tabular-nums"
      )
    ).toBe(true);

    const compliantVue = await eslint.lintText(
      `<template>
  <div class="synthetic-panel">
    <label for="dose-input">Dose</label>
    <input id="dose-input" v-model.number="dose" type="number" />
    <label for="cohort-select">Cohort</label>
    <select id="cohort-select" v-model.number="cohort" class="tabular-nums">
      <option :value="1">Cohort 1</option>
    </select>
    <ClinicalInput id="VS.SYSBP" v-model="sysbp" label="Systolic BP" type="numeric" />
    <time class="sla-timer">{{ remainingSeconds }}s</time>
    <span class="badge-unread tabular-nums">{{ unreadCount }}</span>
    <div id="wallet-balance-amount" class="tabular-nums">\${{ balanceAmount.toFixed(2) }}</div>
    <p class="prose-note">
      Participants whose cumulative stipends reach \${{ thresholdAmount.toFixed(2) }} within a calendar year receive IRS Form 1099-MISC documentation.
    </p>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalInput } from "ui/components";
const dose = ref(10);
const cohort = ref(1);
const sysbp = ref(120);
const remainingSeconds = ref(42);
const unreadCount = ref(5);
const balanceAmount = ref(125);
const thresholdAmount = ref(600);
</script>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticTabularCompliant.vue"),
      }
    );

    const compliantErrors = compliantVue[0].messages.filter(
      (m) => m.ruleId === "custom-vue/require-tabular-nums"
    );
    expect(compliantErrors).toEqual([]);
  });

  it("enforces custom-vue typography lint rules against sub-12px sizes, custom font stacks, and normal numeral overrides across .vue and .css", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const vueViolations = await eslint.lintText(
      `<template>
  <div style="font-size: 11px; font-family: monospace; font-variant-numeric: normal">SUBJ-001</div>
</template>
<style scoped>
.bad-badge {
  font-size: 0.7rem;
  font-family: ui-monospace, monospace;
  font-variant-numeric: normal;
}
</style>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticTypographyBad.vue"),
      }
    );
    const vueMsgs = vueViolations[0].messages;
    expect(
      vueMsgs.filter((m) => m.ruleId === "custom-vue/no-sub12px-font-size")
    ).toHaveLength(2);
    expect(
      vueMsgs.filter((m) => m.ruleId === "custom-vue/no-custom-font-stack")
    ).toHaveLength(2);
    expect(
      vueMsgs.filter((m) => m.ruleId === "custom-vue/require-tabular-nums")
    ).toHaveLength(2);

    const cssViolations = await eslint.lintText(
      `:root {
  --font-mono: monospace, "JetBrains Mono";
  --font-size-2xs: 11px;
}
.raw-code {
  font-family: Courier, monospace;
  font-variant-numeric: normal;
}
`,
      { filePath: path.join(uiDir, "tokens.css") }
    );
    const cssRuleIds = cssViolations[0].messages.map((m) => m.ruleId);
    expect(cssRuleIds).toContain("custom-vue/no-custom-font-stack");
    expect(cssRuleIds).toContain("custom-vue/no-sub12px-font-size");
    expect(cssRuleIds).toContain("custom-vue/require-tabular-nums");

    const compliantTypoVue = await eslint.lintText(
      `<template>
  <span class="subj-code">SUBJ-001</span>
</template>
<style scoped>
.subj-code {
  font-family: var(--semantic-font-mono);
  font-size: var(--font-size-2xs);
  font-variant-numeric: tabular-nums;
}
</style>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticTypographyGood.vue"),
      }
    );
    const typographyErrors = compliantTypoVue[0].messages.filter((m) =>
      [
        "custom-vue/no-sub12px-font-size",
        "custom-vue/no-custom-font-stack",
        "custom-vue/require-tabular-nums",
      ].includes(m.ruleId)
    );
    expect(typographyErrors).toEqual([]);
  });

  it("enforces custom-vue/no-misused-ai-tokens across .vue, .css, and .ts files while permitting governed AI components", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const violationProbes = [
      {
        filePath: path.join(webSrcDir, "views/__SyntheticNonAiView.vue"),
        code: `<template><span style="color: var(--semantic-color-ai)">Status</span></template>\n<style scoped>\n.pill { background: var(--semantic-color-ai-bg); }\n</style>\n`,
        expectedCount: 2,
      },
      {
        filePath: path.join(webSrcDir, "__SyntheticStyles.css"),
        code: `.lookup-candidate {\n  border-color: var(--semantic-color-ai-border);\n}\n`,
        expectedCount: 1,
      },
      {
        filePath: path.join(webSrcDir, "stores/__SyntheticStore.ts"),
        code: `export const BADGE_COLOR = "var(--semantic-color-ai)";\n`,
        expectedCount: 1,
      },
      {
        filePath: path.join(
          uiDir,
          "src/components/clinical/__SyntheticAiButton.vue"
        ),
        code: `<template><button type="button" class="ai-btn">Draft</button></template>\n<style scoped>\n.ai-btn { border-color: var(--semantic-color-ai-border); }\n</style>\n`,
        expectedCount: 1,
      },
    ];

    for (const probe of violationProbes) {
      const [res] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      const aiErrors = res.messages.filter(
        (m) =>
          m.ruleId === "custom-vue/no-misused-ai-tokens" && m.severity === 2
      );
      expect(
        aiErrors,
        `Expected ${probe.expectedCount} no-misused-ai-tokens error(s) for ${probe.filePath}`
      ).toHaveLength(probe.expectedCount);
    }

    const allowedProbes = [
      {
        filePath: path.join(webSrcDir, "components/ai/AiLabel.vue"),
        code: `<template><span class="ai-pill">AI-assisted</span></template>\n<style scoped>\n.ai-pill { background: var(--semantic-color-ai-bg); color: var(--semantic-color-ai); }\n</style>\n`,
      },
    ];

    for (const probe of allowedProbes) {
      const [res] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      const aiErrors = res.messages.filter(
        (m) => m.ruleId === "custom-vue/no-misused-ai-tokens"
      );
      expect(aiErrors).toEqual([]);
    }
  });
});
