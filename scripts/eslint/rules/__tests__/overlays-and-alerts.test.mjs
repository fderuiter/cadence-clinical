import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST } from "../../allowlists/index.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../../..");
const webSrcDir = path.join(repoRoot, "apps/web/src");
const portalSrcDir = path.join(repoRoot, "apps/subject-portal/src");

describe("ESLint overlay and native alert guardrails", () => {
  it("rejects raw .modal-overlay / .modal-backdrop divs (even with useFocusTrap) and vuejs-accessibility backdrop suppressions via custom-vue/no-raw-overlays in eslint.config.mjs", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const rawOverlayResults = await eslint.lintText(
      `<template>
  <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
  <div v-if="open" class="modal-overlay" @click.self="open = false">
    <div class="modal-card"><h3>Raw Dialog</h3></div>
  </div>
</template>
<script setup>
import { ref } from "vue";
const open = ref(true);
</script>
`,
      { filePath: path.join(webSrcDir, "views/__SyntheticRawOverlay.vue") }
    );

    const ruleIds = rawOverlayResults[0].messages.map((m) => m.ruleId);
    expect(
      ruleIds.filter((id) => id === "custom-vue/no-raw-overlays").length
    ).toBeGreaterThanOrEqual(2);

    const guardedRawModalProbes = [
      {
        filePath: path.join(
          webSrcDir,
          "features/signatures/components/SignatureCaptureModal.vue"
        ),
        code: `<template>
  <div v-if="open" class="modal-overlay" role="dialog" aria-modal="true" aria-label="Raw Signature">
    <div class="modal">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui/composables";
const open = ref(true);
const modalRef = ref(null);
useFocusTrap(modalRef, { isOpen: open });
</script>
`,
      },
      {
        filePath: path.join(
          webSrcDir,
          "components/tickets/TicketSignModal.vue"
        ),
        code: `<template>
  <div v-if="open" class="modal-backdrop" role="presentation" @click.self="open = false">
    <div ref="modalRef" class="modal-dialog" role="dialog" aria-modal="true" aria-label="Raw Ticket Sign">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui/composables";
const open = ref(true);
const modalRef = ref(null);
useFocusTrap(modalRef, { isOpen: open });
</script>
`,
      },
      {
        filePath: path.join(
          webSrcDir,
          "components/clinical/BulkIpKitReconciliationDrawer.vue"
        ),
        code: `<template>
  <div v-if="open" class="drawer-backdrop" role="presentation" @click.self="open = false">
    <aside ref="drawerRef" class="drawer-panel" role="dialog" aria-modal="true" aria-label="Raw Drawer">Body</aside>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui/composables";
const open = ref(true);
const drawerRef = ref(null);
useFocusTrap(drawerRef, { isOpen: open });
</script>
`,
      },
      {
        filePath: path.join(webSrcDir, "components/ContextualHelpDrawer.vue"),
        code: `<template>
  <div v-if="open" class="drawer-overlay" role="presentation" @click.self="open = false">
    <aside ref="drawerRef" class="drawer-panel" role="dialog" aria-modal="true" aria-label="Raw Help Drawer">Body</aside>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui/composables";
const open = ref(true);
const drawerRef = ref(null);
useFocusTrap(drawerRef, { isOpen: open });
</script>
`,
      },
    ];

    for (const probe of guardedRawModalProbes) {
      const [probeResult] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      const overlayErrors = probeResult.messages.filter(
        (m) => m.ruleId === "custom-vue/no-raw-overlays"
      );
      expect(
        overlayErrors.length,
        `Expected custom-vue/no-raw-overlays error on ${path.relative(repoRoot, probe.filePath)}`
      ).toBeGreaterThanOrEqual(1);
    }

    const compliantResults = await eslint.lintText(
      `<template>
  <ClinicalModal v-model="open" :teleport="false" title="Compliant Dialog">
    <p>Guarded modal content</p>
  </ClinicalModal>
</template>
<script setup>
import { ref } from "vue";
import { ClinicalModal } from "ui/components";
const open = ref(true);
</script>
`,
      {
        filePath: path.join(webSrcDir, "views/__SyntheticCompliantOverlay.vue"),
      }
    );

    const compliantErrors = compliantResults[0].messages.filter(
      (m) => m.ruleId === "custom-vue/no-raw-overlays"
    );
    expect(compliantErrors).toEqual([]);
  });

  it("enforces no-alert: error across .js, .ts, and .vue files in eslint.config.mjs", async () => {
    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    const checkedConfigPaths = [
      "apps/web/src/composables/useConfirmDialog.js",
      "apps/web/src/stores/clinical.ts",
      "apps/web/src/components/clinical/LabGovernanceConsole.vue",
      "apps/web/src/views/RulesView.vue",
      "apps/web/src/views/MdrView.vue",
      "apps/web/src/views/EcrfView.vue",
      "apps/web/src/views/QualityCockpitView.vue",
      "apps/subject-portal/src/main.js",
      "packages/ui/src/components/clinical/ClinicalModal.vue",
    ];

    for (const relPath of checkedConfigPaths) {
      const resolvedConfig = await eslint.calculateConfigForFile(
        path.join(repoRoot, relPath)
      );
      const ruleConfig = resolvedConfig.rules?.["no-alert"];
      const severity = Array.isArray(ruleConfig) ? ruleConfig[0] : ruleConfig;
      expect(severity, `Expected no-alert: error (2) for ${relPath}`).toBe(2);
    }

    const probes = [
      {
        filePath: path.join(webSrcDir, "composables/__SyntheticAlert.js"),
        code: 'export function run() {\n  window.confirm("Blocked?");\n}\n',
      },
      {
        filePath: path.join(webSrcDir, "stores/__SyntheticAlert.ts"),
        code: 'export function run(): void {\n  window.alert("Blocked!");\n}\n',
      },
      {
        filePath: path.join(webSrcDir, "views/__SyntheticAlert.vue"),
        code: '<template><button type="button" @click="ask">Ask</button></template>\n<script setup lang="ts">\nfunction ask() {\n  prompt("Reason?");\n}\n</script>\n',
      },
    ];

    for (const probe of probes) {
      const [result] = await eslint.lintText(probe.code, {
        filePath: probe.filePath,
      });
      const alertErrors = result.messages.filter(
        (m) => m.ruleId === "no-alert" && m.severity === 2
      );
      expect(
        alertErrors.length,
        `Expected no-alert error (severity 2) on ${path.relative(repoRoot, probe.filePath)}`
      ).toBe(1);
    }
  });

  it("keeps legacy raw-overlay allowlists empty and rejects synthetic raw modals across web and subject-portal", async () => {
    expect([...LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST]).toEqual([]);

    const noRawOverlaysRuleSrc = fs.readFileSync(
      path.join(repoRoot, "scripts/eslint/rules/no-raw-overlays.mjs"),
      "utf-8"
    );
    expect(noRawOverlaysRuleSrc).not.toContain("importsFocusTrap");

    const drawerGuardSrc = fs.readFileSync(
      path.join(repoRoot, "scripts/eslint-drawer-overlay-guard.mjs"),
      "utf-8"
    );
    expect(drawerGuardSrc).not.toContain("SyncDrawer.vue");

    const { ESLint } = await import("eslint");
    const eslint = new ESLint({
      cwd: repoRoot,
      overrideConfigFile: path.join(repoRoot, "eslint.config.mjs"),
    });

    for (const probePath of [
      path.join(portalSrcDir, "components/__SyntheticPortalRawModal.vue"),
      path.join(portalSrcDir, "components/SyncDrawer.vue"),
      path.join(webSrcDir, "components/__SyntheticWebRawDialog.vue"),
    ]) {
      const [res] = await eslint.lintText(
        `<template>
  <div v-if="open" class="modal-overlay" role="presentation" @click.self="open = false">
    <div ref="el" role="dialog" aria-modal="true" aria-label="Synthetic">Body</div>
  </div>
</template>
<script setup>
import { ref } from "vue";
import { useFocusTrap } from "ui/composables";
const open = ref(true);
const el = ref(null);
useFocusTrap(el, { isOpen: open });
</script>
`,
        { filePath: probePath }
      );
      expect(
        res.messages.some((m) => m.ruleId === "custom-vue/no-raw-overlays"),
        `Expected custom-vue/no-raw-overlays rejection on ${path.relative(repoRoot, probePath)}`
      ).toBe(true);
    }
  });
});
