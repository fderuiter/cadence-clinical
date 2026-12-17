import { defineConfig } from "vitest/config";

export default defineConfig({
  test: {
    pool: "threads",
    include: [
      "tools/eslint-plugin-cadence/*.test.mjs",
      "tools/frontend-checks/*.spec.mjs",
    ],
  },
});
