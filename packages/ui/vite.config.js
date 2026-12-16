import { defineConfig } from "vite";
import vue from "@vitejs/plugin-vue";
import { resolve } from "path";
import { fileURLToPath } from "url";

const __dirname = fileURLToPath(new URL(".", import.meta.url));

export default defineConfig({
  plugins: [vue()],
  build: {
    lib: {
      entry: {
        index: resolve(__dirname, "index.js"),
        components: resolve(__dirname, "components.js"),
        composables: resolve(__dirname, "composables.js"),
        icons: resolve(__dirname, "icons.js"),
        signing: resolve(__dirname, "signing.js"),
        session: resolve(__dirname, "session.js"),
        scope: resolve(__dirname, "callerScope.js"),
        transport: resolve(__dirname, "transport.js"),
        econsent: resolve(__dirname, "econsent.js"),
        builders: resolve(__dirname, "builders.js"),
        theme: resolve(__dirname, "src/utils/themeController.js"),
        clinical: resolve(__dirname, "src/clinical/index.ts"),
        workflows: resolve(__dirname, "src/workflows/index.ts"),
      },
      formats: ["es"],
    },
    rollupOptions: {
      onwarn(warning, warn) {
        if (warning.code === "INEFFECTIVE_DYNAMIC_IMPORT") {
          return;
        }
        warn(warning);
      },
      // Externalize dependencies that shouldn't be bundled into your library
      external: [
        "vue",
        "pinia",
        "axe-core",
        "lucide-vue-next",
        /^lucide-vue-next\//,
      ],
      output: {
        format: "es",
        entryFileNames: "[name].js",
        preserveModules: true,
        preserveModulesRoot: __dirname,
      },
    },
  },
  test: {
    coverage: {
      provider: "v8",
      reporter: ["text", "json", "html"],
      // Every hand-written source file counts (ADR-2530), including the components that no test reaches yet.
      include: ["*.js", "src/**/*.{js,ts,vue}"],
      exclude: [
        "*.config.js",
        "**/*.d.ts",
        "dist/**",
        "scripts/**",
        "tests/**",
      ],
      thresholds: {
        // A ratchet floor under the whole package: raise it when coverage rises, never lower it.
        lines: 44,
        statements: 43,
        functions: 35,
        branches: 38,
        // The Part 11 signing and eConsent helpers carry the 80 percent file gate (#5335).
        "{signing,econsent}.js": {
          lines: 80,
          functions: 80,
          branches: 80,
          statements: 80,
        },
      },
    },
  },
});
