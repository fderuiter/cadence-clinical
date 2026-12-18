import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../../..");
const uiDir = path.join(repoRoot, "packages/ui");
const webSrcDir = path.join(repoRoot, "apps/web/src");
const portalFeaturesDir = path.join(
  repoRoot,
  "apps/subject-portal/src/features"
);

describe("ESLint accessibility, focus handoff, and emoji guardrails", () => {
  it("rejects unlabeled glyph buttons (Vue & VitePress JS) and mismatched static aria-labels via custom-vue AST rules", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const unlabeledVueResults = await eslint.lintText(
      `<template>
  <div>
    <button type="button" title="Delete row">✕</button>
    <button type="button">{{ isOpen ? "▾" : "▸" }}</button>
    <button type="button" aria-label="Open Batch Document Upload Drawer"><ClinicalIcon name="upload" /> Batch Upload</button>
    <button type="button" aria-label="Switch User Persona / Role"><span>{{ activeLabel }}</span></button>
  </div>
</template>
<script setup>
import { ref } from "vue";
const isOpen = ref(false);
const activeLabel = ref("CRA Monitor");
</script>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticA11yViolations.vue"),
      }
    );

    const vueRuleIds = unlabeledVueResults[0].messages.map((m) => m.ruleId);
    expect(
      vueRuleIds.filter((id) => id === "custom-vue/no-unlabeled-glyph-button")
    ).toHaveLength(2);
    expect(
      vueRuleIds.filter((id) => id === "custom-vue/no-aria-label-mismatch")
    ).toHaveLength(2);

    const vitepressJsResults = await eslint.lintText(
      `export function mountToolbar() {
  const btnZoom = document.createElement("button");
  btnZoom.innerText = "+";
  return btnZoom;
}
`,
      {
        filePath: path.join(
          repoRoot,
          "docs/.vitepress/theme/__SyntheticToolbar.js"
        ),
      }
    );
    expect(vitepressJsResults[0].messages.map((m) => m.ruleId)).toContain(
      "custom-vue/no-unlabeled-glyph-button"
    );

    const compliantVueResults = await eslint.lintText(
      `<template>
  <div>
    <ClinicalIconButton label="Delete row 1">✕</ClinicalIconButton>
    <button type="button">Verify <span class="sr-only">Vital Signs</span></button>
    <button type="button" aria-label="Batch Upload — Open Batch Document Upload Drawer"><ClinicalIcon name="upload" /> Batch Upload</button>
  </div>
</template>
<script setup>
import { ClinicalIcon, ClinicalIconButton } from "ui/components";
</script>
`,
      { filePath: path.join(webSrcDir, "views/__SyntheticA11yCompliant.vue") }
    );
    const a11yErrors = compliantVueResults[0].messages.filter(
      (m) =>
        m.ruleId === "custom-vue/no-unlabeled-glyph-button" ||
        m.ruleId === "custom-vue/no-aria-label-mismatch"
    );
    expect(a11yErrors).toEqual([]);
  });

  it("bans vuejs-accessibility eslint-disable suppressions across packages/ui and live operational hub files via custom-vue/no-vuejs-a11y-suppression", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const suppressedHubResults = await eslint.lintText(
      `<template>
  <div>
    <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
    <div class="ticket-card" @click="open">Card</div>
  </div>
</template>
<script setup>
/* eslint-disable vuejs-accessibility/form-control-has-label */
const open = () => {};
</script>
`,
      {
        filePath: path.join(webSrcDir, "views/TicketsView.vue"),
      }
    );

    expect(
      suppressedHubResults[0].messages.filter(
        (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
      )
    ).toHaveLength(2);

    const suppressedUiResults = await eslint.lintText(
      `<template>
  <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
  <div @mousedown="drag">Viewport</div>
</template>
<script setup>
const drag = () => {};
</script>
`,
      {
        filePath: path.join(uiDir, "src/components/MediaPlayer.vue"),
      }
    );

    expect(
      suppressedUiResults[0].messages.filter(
        (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
      )
    ).toHaveLength(1);

    const cleanHubResults = await eslint.lintText(
      `<template>
  <button type="button" class="ticket-card" @click="open">Open Ticket</button>
</template>
<script setup>
const open = () => {};
</script>
`,
      {
        filePath: path.join(webSrcDir, "views/TicketsView.vue"),
      }
    );

    expect(
      cleanHubResults[0].messages.filter(
        (m) => m.ruleId === "custom-vue/no-vuejs-a11y-suppression"
      )
    ).toEqual([]);
  });

  it("enforces custom-vue/require-inline-focus-handoff across dropzones, error alerts, and subject-portal retry scripts (ADR-2676)", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const invalidProbes = [
      {
        filePath: path.join(
          uiDir,
          "src/components/clinical/__SyntheticDropzoneInvalid.vue"
        ),
        code: `<template>\n  <div>\n    <button type="button" class="clinical-dropzone-browse-btn">Browse</button>\n    <button v-if="hasFile" type="button" class="clinical-dropzone-remove-btn" @click="emit('remove')">Remove</button>\n  </div>\n</template>\n<script setup>\ndefineProps({ hasFile: Boolean });\nconst emit = defineEmits(["remove"]);\n</script>\n`,
      },
      {
        filePath: path.join(
          webSrcDir,
          "components/canvas/__SyntheticErrorAlertInvalid.vue"
        ),
        code: `<template>\n  <div role="alert">\n    <button type="button" data-testid="canvas-error-retry" @click="$emit('retry')">Retry</button>\n  </div>\n</template>\n<script setup>\ndefineEmits(["retry"]);\n</script>\n`,
      },
      {
        filePath: path.join(
          portalFeaturesDir,
          "__SyntheticPortalRetryInvalid.js"
        ),
        code: `export async function retrySyntheticVisits() {\n  await Promise.resolve();\n}\n`,
      },
    ];

    for (const probe of invalidProbes) {
      const [result] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      const focusErrors = result.messages.filter(
        (m) =>
          m.ruleId === "custom-vue/require-inline-focus-handoff" &&
          m.severity === 2
      );
      expect(
        focusErrors,
        `Expected require-inline-focus-handoff error for ${probe.filePath}`
      ).toHaveLength(1);
    }

    const validProbes = [
      {
        filePath: path.join(
          uiDir,
          "src/components/clinical/ClinicalDropzone.vue"
        ),
        code: fs.readFileSync(
          path.join(uiDir, "src/components/clinical/ClinicalDropzone.vue"),
          "utf-8"
        ),
      },
      {
        filePath: path.join(
          webSrcDir,
          "components/canvas/CanvasErrorAlert.vue"
        ),
        code: fs.readFileSync(
          path.join(webSrcDir, "components/canvas/CanvasErrorAlert.vue"),
          "utf-8"
        ),
      },
      {
        filePath: path.join(portalFeaturesDir, "compliance.js"),
        code: fs.readFileSync(
          path.join(portalFeaturesDir, "compliance.js"),
          "utf-8"
        ),
      },
    ];

    for (const probe of validProbes) {
      const [result] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      expect(
        result.messages.filter(
          (m) => m.ruleId === "custom-vue/require-inline-focus-handoff"
        )
      ).toEqual([]);
    }
  });

  it("enforces custom-vue/no-emoji-glyphs and PascalCase no-unlabeled-glyph-button in ESLint", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({ cwd: repoRoot });

    const rocket = String.fromCodePoint(0x1f680);
    const flagUs = String.fromCodePoint(0x1f1fa, 0x1f1f8);
    const keycapOne = "1\uFE0F\u20E3";

    const [vueRes] = await eslint.lintText(
      `<template><div>${rocket}</div></template>\n`,
      { filePath: path.join(repoRoot, "apps/web/src/views/EmojiProbe.vue") }
    );
    expect(
      vueRes.messages.some((m) => m.ruleId === "custom-vue/no-emoji-glyphs")
    ).toBe(true);

    const [jsonRes] = await eslint.lintText(
      JSON.stringify({ flag: flagUs, step: keycapOne }) + "\n",
      { filePath: path.join(repoRoot, "apps/web/src/locales/en.json") }
    );
    expect(
      jsonRes.messages.some((m) => m.ruleId === "custom-vue/no-emoji-glyphs")
    ).toBe(true);

    const [btnBad] = await eslint.lintText(
      '<template><button type="button"><ClinicalIcon name="x" /></button></template>\n',
      { filePath: path.join(repoRoot, "apps/web/src/views/BtnProbe.vue") }
    );
    expect(
      btnBad.messages.some(
        (m) => m.ruleId === "custom-vue/no-unlabeled-glyph-button"
      )
    ).toBe(true);

    const [btnGood] = await eslint.lintText(
      '<template><button type="button" aria-label="Close dialog"><ClinicalIcon name="x" /></button></template>\n',
      { filePath: path.join(repoRoot, "apps/web/src/views/BtnProbe.vue") }
    );
    expect(
      btnGood.messages.some(
        (m) => m.ruleId === "custom-vue/no-unlabeled-glyph-button"
      )
    ).toBe(false);
  });
});
