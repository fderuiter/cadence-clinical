import { resolve } from "node:path";
import { ESLint } from "eslint";
import { describe, expect, it } from "vitest";

const repoRoot = resolve(__dirname, "../../../..");

describe("custom-vue/no-raw-gateway-fetch ESLint guardrail", () => {
  const eslint = new ESLint({
    cwd: repoRoot,
    overrideConfigFile: resolve(repoRoot, "eslint.config.mjs"),
  });

  it.each([
    [
      "apps/web/src/views/SampleFetchView.vue",
      `<template><div /></template>
<script setup lang="ts">
async function load() {
  await fetch("/api/v1/studies");
}
void load;
</script>
`,
    ],
    [
      "apps/web/src/components/SampleFetchComponent.ts",
      `export async function load() {
  return window.fetch("/api/v1/studies");
}
`,
    ],
    [
      "apps/web/src/composables/useSampleFetch.ts",
      `export async function useSampleFetch() {
  return globalThis.fetch("/api/v1/studies");
}
`,
    ],
    [
      "apps/web/src/stores/sampleFetchStore.js",
      `export async function fetchFromStore() {
  return fetch("/api/v1/studies");
}
`,
    ],
  ])("rejects raw fetch in %s", async (relPath, code) => {
    const [result] = await eslint.lintText(code, {
      filePath: resolve(repoRoot, relPath),
    });
    const ruleIds = result.messages.map((m) => m.ruleId);
    expect(ruleIds).toContain("custom-vue/no-raw-gateway-fetch");
  });

  it("permits transport-layer fetch inside apps/web/src/api/", async () => {
    const [result] = await eslint.lintText(
      `export async function rawTransport(url: string) {
  return globalThis.fetch(url);
}
`,
      {
        filePath: resolve(repoRoot, "apps/web/src/api/sampleTransport.ts"),
      }
    );
    const ruleIds = result.messages.map((m) => m.ruleId);
    expect(ruleIds).not.toContain("custom-vue/no-raw-gateway-fetch");
  });
});
