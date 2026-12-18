import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../../..");
const uiDir = path.join(repoRoot, "packages/ui");
const webSrcDir = path.join(repoRoot, "apps/web/src");
const portalSrcDir = path.join(repoRoot, "apps/subject-portal/src");

describe("ESLint clinical tabs, tables, scroll wrappers, and button state guardrails", () => {
  it("enforces custom-vue/no-unscoped-clinical-tabs-css against unscoped list-class, tab-class, and active-tab-class selectors while permitting :deep(...) and variants", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const invalidCode = `<template>
  <ClinicalTabs
    v-model="active"
    :tabs="tabs"
    aria-label="Workspace sections"
    list-class="custom-tab-bar"
    :tab-class="['custom-tab-btn']"
    active-tab-class="is-selected-tab"
  />
</template>
<script setup>
import { ref } from "vue";
import { ClinicalTabs } from "ui/components";
const active = ref("a");
const tabs = [{ id: "a", label: "Alpha" }];
</script>
<style scoped>
.custom-tab-bar {
  display: flex;
}
.custom-tab-btn {
  padding: 8px;
}
@media (max-width: 768px) {
  .is-selected-tab {
    font-weight: 700;
  }
}
</style>
`;
    const [invalidResult] = await eslint.lintText(invalidCode, {
      filePath: path.join(webSrcDir, "views/__SyntheticTabsInvalid.vue"),
    });
    const unscopedErrors = invalidResult.messages.filter(
      (m) =>
        m.ruleId === "custom-vue/no-unscoped-clinical-tabs-css" &&
        m.severity === 2
    );
    expect(unscopedErrors).toHaveLength(3);

    const validDeepAndVariantCode = `<template>
  <div>
    <ClinicalTabs
      v-model="active"
      :tabs="tabs"
      variant="pills"
      overflow="scroll"
      aria-label="Primary tabs"
    />
    <ClinicalTabs
      v-model="active"
      :tabs="tabs"
      variant="underline"
      aria-label="Deep escaped tabs"
      list-class="escaped-tab-bar"
      tab-class="escaped-tab-btn"
    />
  </div>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalTabs } from "ui/components";
const active = ref("a");
const tabs = [{ id: "a", label: "Alpha" }];
</script>
<style scoped>
:deep(.escaped-tab-bar) {
  margin-bottom: 8px;
}
.wrapper :deep(.escaped-tab-btn:not(:disabled)) {
  letter-spacing: 0.01em;
}
</style>
`;
    const [validResult] = await eslint.lintText(validDeepAndVariantCode, {
      filePath: path.join(webSrcDir, "views/__SyntheticTabsValid.vue"),
    });
    expect(
      validResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-unscoped-clinical-tabs-css"
      )
    ).toEqual([]);
  });

  it("enforces subject-portal focus outline lint, custom-vue/no-raw-clinical-table, and custom-vue/no-unguarded-button-state in ESLint", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const [portalBadCss] = await eslint.lintText(
      `.global-drawer {\n  outline: none;\n}\n`,
      { filePath: path.join(portalSrcDir, "__SyntheticPortalBad.css") }
    );
    expect(
      portalBadCss.messages.filter(
        (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
      )
    ).toHaveLength(1);

    const [portalGoodCss] = await eslint.lintText(
      `.global-drawer:focus:not(:focus-visible),\nh2[tabindex="-1"]:focus-visible {\n  outline: none;\n}\n`,
      { filePath: path.join(portalSrcDir, "__SyntheticPortalGood.css") }
    );
    expect(
      portalGoodCss.messages.filter(
        (m) => m.ruleId === "custom-vue/no-suppressed-focus-outline"
      )
    ).toEqual([]);

    const rawTableSfc = `<template>
  <table>
    <thead><tr><th scope="col">ID</th></tr></thead>
    <tbody><tr><td>1</td></tr></tbody>
  </table>
</template>
`;
    const [migratedTableViolation] = await eslint.lintText(rawTableSfc, {
      filePath: path.join(webSrcDir, "components/canvas/SitesSection.vue"),
    });
    expect(
      migratedTableViolation.messages.filter(
        (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
      )
    ).toHaveLength(1);

    const [portalTableViolation] = await eslint.lintText(rawTableSfc, {
      filePath: path.join(portalSrcDir, "views/ComplianceView.vue"),
    });
    expect(
      portalTableViolation.messages.filter(
        (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
      )
    ).toHaveLength(1);

    const [exemptMatrixResult] = await eslint.lintText(rawTableSfc, {
      filePath: path.join(
        webSrcDir,
        "components/clinical/ClinicalSoAMatrix.vue"
      ),
    });
    expect(
      exemptMatrixResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-raw-clinical-table"
      )
    ).toEqual([]);

    const [unguardedBtnResult] = await eslint.lintText(
      `<template>
  <button class="btn-submit" @click="save">Save</button>
</template>
<script setup>
const save = () => {};
</script>
<style scoped>
.btn-submit:hover {
  opacity: 0.9;
}
</style>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticUnguardedBtn.vue"),
      }
    );
    const btnViolations = unguardedBtnResult.messages.filter(
      (m) => m.ruleId === "custom-vue/no-unguarded-button-state"
    );
    expect(btnViolations).toHaveLength(2);

    const [guardedBtnResult] = await eslint.lintText(
      `<template>
  <button type="button" class="btn-submit" @click="save">Save</button>
</template>
<script setup>
const save = () => {};
</script>
<style scoped>
.btn-submit:not(:disabled):hover {
  opacity: 0.9;
}
</style>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticGuardedBtn.vue"),
      }
    );
    expect(
      guardedBtnResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-unguarded-button-state"
      )
    ).toEqual([]);
  });

  it("fails ESLint when a scroll wrapper omits position: relative or when ClinicalDataTable contains Unicode sort characters", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const [badCssScroll] = await eslint.lintText(
      `.table-wrap {\n  overflow-x: auto;\n}\n`,
      { filePath: path.join(webSrcDir, "components/__BadScroll.css") }
    );
    expect(
      badCssScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toHaveLength(1);

    const [badVueInlineScroll] = await eslint.lintText(
      `<template>\n  <div style="overflow-x: auto">content</div>\n</template>\n`,
      { filePath: path.join(webSrcDir, "views/__BadInlineScroll.vue") }
    );
    expect(
      badVueInlineScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toHaveLength(1);

    const [goodCssScroll] = await eslint.lintText(
      `.table-wrap {\n  position: relative;\n  overflow-x: auto;\n}\n`,
      { filePath: path.join(webSrcDir, "components/__GoodScroll.css") }
    );
    expect(
      goodCssScroll.messages.filter(
        (m) => m.ruleId === "custom-vue/require-scroll-wrapper-relative"
      )
    ).toEqual([]);

    const [badUnicodeSort] = await eslint.lintText(
      `<template>\n  <button type="button" class="sort-button">Name <span>⇅</span></button>\n</template>\n`,
      {
        filePath: path.join(
          uiDir,
          "src/components/clinical/__ClinicalDataTableSortProbe.vue"
        ),
      }
    );
    expect(
      badUnicodeSort.messages.filter(
        (m) => m.ruleId === "custom-vue/no-unicode-sort-glyphs"
      )
    ).toHaveLength(1);
  });
});
