import path from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig } from "vitest/config";

const repoRoot = path.dirname(fileURLToPath(import.meta.url));
const evidenceDir = process.env.CADENCE_TEST_EVIDENCE_DIR?.trim();

export default defineConfig({
  test: {
    environment: "node",
    testTimeout: 30000,
    include: [
      "docs/.vitepress/**/*.test.mjs",
      "scripts/tests/**/*.test.mjs",
      "scripts/eslint/rules/__tests__/**/*.test.mjs",
    ],
    exclude: [
      "**/node_modules/**",
      "**/dist/**",
      "docs/.vitepress/{.temp,cache,dist}/**",
    ],
    ...(evidenceDir
      ? {
          reporters: ["default", "junit"],
          outputFile: {
            junit: path.resolve(repoRoot, evidenceDir, "vitest-docs.xml"),
          },
        }
      : {}),
  },
});
