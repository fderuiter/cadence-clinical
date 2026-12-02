import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { build } from "vite";
import { describe, expect, it, vi } from "vitest";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import * as uiExports from "../index.js";
import * as vectorExports from "../src/icons/vectors/index.js";
import { createClinicalVectorIcon } from "../src/icons/createClinicalVectorIcon.js";
import { evaluateShouldThrowOnUnknownIcon } from "../src/icons/iconNames.js";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const UI_ROOT = path.resolve(__dirname, "..");

describe("Curated clinical vector icons, environment guard, and lazy route split", () => {
  it("exports all curated PascalCase vector icons with ISC/MIT attribution and 1.75px SVG parity at 16px and 20px", async () => {
    const licenseText = fs.readFileSync(
      path.join(UI_ROOT, "src/icons/LICENSE.md"),
      "utf8"
    );
    expect(licenseText).toContain("ISC License");
    expect(licenseText).toContain("The MIT License (MIT)");
    expect(licenseText).toContain("Cole Bemis");
    expect(licenseText).toContain("Lucide Contributors");

    expect("CLINICAL_ROUTE_ICONS" in uiExports).toBe(false);
    expect("CLINICAL_ICONS" in uiExports).toBe(false);

    const exportedNames = Object.keys(vectorExports).sort();
    expect(exportedNames.length).toBeGreaterThanOrEqual(108);

    for (const iconExportName of exportedNames) {
      const IconComp = uiExports[iconExportName];
      expect(typeof IconComp).toBe("function");
      expect(typeof IconComp.iconName).toBe("string");
      expect(Array.isArray(IconComp.iconNode)).toBe(true);
      expect(IconComp.iconNode.length).toBeGreaterThan(0);

      for (const size of [16, 20]) {
        const ssrHtml = await renderToString(
          createSSRApp({
            render: () =>
              h(IconComp, {
                size,
                strokeWidth: 1.75,
                "aria-hidden": "true",
                focusable: "false",
                class: "clinical-icon",
              }),
          })
        );
        expect(ssrHtml).toContain(`width="${size}"`);
        expect(ssrHtml).toContain(`height="${size}"`);
        expect(ssrHtml).toContain('stroke-width="1.75"');
        expect(ssrHtml).toContain('aria-hidden="true"');
        expect(ssrHtml).toContain('focusable="false"');
        expect(ssrHtml).toContain("lucide");
        expect(ssrHtml).toContain(`lucide-${IconComp.iconName}`);
        expect(ssrHtml).toContain("clinical-icon");

        const serializedSvg = uiExports.renderClinicalIconSvg(IconComp, {
          size,
          className: "extra-token",
        });
        expect(serializedSvg).toContain(`width="${size}"`);
        expect(serializedSvg).toContain(`height="${size}"`);
        expect(serializedSvg).toContain('stroke-width="1.75"');
        expect(serializedSvg).toContain('aria-hidden="true"');
        expect(serializedSvg).toContain('focusable="false"');
        expect(serializedSvg).toContain('class="clinical-icon extra-token"');
      }
    }
  });

  it("supports absoluteStrokeWidth, accessible role/label overrides, default slots, and custom functional VNode serialization", async () => {
    const CustomProbeIcon = createClinicalVectorIcon("probe-node", [
      ["circle", { cx: "12", cy: "12", r: "9" }],
    ]);

    const scaledHtml = await renderToString(
      createSSRApp({
        render: () =>
          h(
            CustomProbeIcon,
            {
              size: 12,
              strokeWidth: 2,
              absoluteStrokeWidth: true,
              role: "img",
              "aria-label": "Signal active",
            },
            { default: () => h("title", "Signal active") }
          ),
      })
    );
    expect(scaledHtml).toContain('stroke-width="4"');
    expect(scaledHtml).toContain('role="img"');
    expect(scaledHtml).toContain('aria-label="Signal active"');
    expect(scaledHtml).not.toContain('aria-hidden="true"');
    expect(scaledHtml).toContain("<title>Signal active</title>");

    const plainFunctional = () =>
      h("svg", {}, [h("path", { d: "M4 12h16", strokeLinecap: "round" })]);
    const fallbackSvg = uiExports.renderClinicalIconSvg(plainFunctional, {
      size: 20,
    });
    expect(fallbackSvg).toContain(
      '<path d="M4 12h16" stroke-linecap="round" />'
    );
    expect(fallbackSvg).toContain('width="20"');
  });

  it("reads import.meta.env before globalThis.process in shouldThrowOnUnknownIcon and returns false in production browsers", () => {
    expect(uiExports.shouldThrowOnUnknownIcon()).toBe(true);

    expect(
      evaluateShouldThrowOnUnknownIcon(
        { PROD: true, DEV: false, MODE: "production" },
        { env: { NODE_ENV: "development" } }
      )
    ).toBe(false);
    expect(
      evaluateShouldThrowOnUnknownIcon(
        { PROD: true, DEV: false, MODE: "demo" },
        undefined
      )
    ).toBe(false);
    expect(
      evaluateShouldThrowOnUnknownIcon(
        { PROD: false, DEV: false, MODE: "production" },
        undefined
      )
    ).toBe(false);
    expect(
      evaluateShouldThrowOnUnknownIcon(
        { PROD: false, DEV: true, MODE: "development" },
        undefined
      )
    ).toBe(true);
    expect(
      evaluateShouldThrowOnUnknownIcon({ MODE: "staging" }, undefined)
    ).toBe(true);
    expect(
      evaluateShouldThrowOnUnknownIcon(
        { PROD: false, DEV: true, MODE: "test" },
        { env: { NODE_ENV: "production" } }
      )
    ).toBe(false);

    // Browser runtime where neither import.meta.env nor globalThis.process exists
    expect(evaluateShouldThrowOnUnknownIcon(null, undefined)).toBe(false);
    expect(
      evaluateShouldThrowOnUnknownIcon(null, {
        env: { NODE_ENV: "development" },
      })
    ).toBe(true);
    expect(
      evaluateShouldThrowOnUnknownIcon(null, {
        env: { NODE_ENV: "production" },
      })
    ).toBe(false);

    try {
      vi.stubEnv("PROD", true);
      expect(uiExports.shouldThrowOnUnknownIcon()).toBe(false);
    } finally {
      vi.unstubAllEnvs();
    }

    // Production fallback returns info icon without throwing
    const previousNodeEnv = process.env.NODE_ENV;
    try {
      process.env.NODE_ENV = "production";
      expect(uiExports.shouldThrowOnUnknownIcon()).toBe(false);
      expect(uiExports.resolveClinicalIcon("unknown-prod-icon")).toBe(
        uiExports.CLINICAL_SHELL_ICONS.info
      );
      expect(
        uiExports.renderClinicalIconSvg("unknown-prod-icon", { size: 16 })
      ).toContain('stroke-width="1.75"');
    } finally {
      if (previousNodeEnv === undefined) {
        delete process.env.NODE_ENV;
      } else {
        process.env.NODE_ENV = previousNodeEnv;
      }
    }
  });

  it("builds packages/ui without INEFFECTIVE_DYNAMIC_IMPORT warnings and keeps routeIcons decoupled from index.js", async () => {
    const warnings = [];
    const buildResult = await build({
      root: UI_ROOT,
      configFile: path.join(UI_ROOT, "vite.config.js"),
      logLevel: "silent",
      build: {
        write: false,
        rollupOptions: {
          onwarn(warning) {
            warnings.push(warning);
          },
        },
      },
    });

    const ineffectiveWarnings = warnings.filter(
      (w) => w.code === "INEFFECTIVE_DYNAMIC_IMPORT"
    );
    expect(ineffectiveWarnings).toEqual([]);

    const outputs = Array.isArray(buildResult) ? buildResult : [buildResult];
    const esOutput = outputs.find((entry) =>
      entry.output?.some((chunk) => chunk.fileName === "index.js")
    );
    expect(esOutput).toBeDefined();

    const esChunks = esOutput.output.filter((item) => item.type === "chunk");
    const allImports = esChunks.flatMap((c) => [
      ...c.imports,
      ...c.dynamicImports,
    ]);
    expect(allImports.filter((imp) => imp.includes("lucide-vue-next"))).toEqual(
      []
    );

    const rootIndexChunk = esChunks.find((c) => c.fileName === "index.js");
    expect(rootIndexChunk).toBeDefined();
    expect(
      rootIndexChunk.imports.some((imp) => imp.includes("routeIcons"))
    ).toBe(false);

    const loaderChunk = esChunks.find((c) =>
      c.fileName.endsWith("src/icons/routeIconLoader.js")
    );
    expect(loaderChunk).toBeDefined();
    expect(
      loaderChunk.dynamicImports.some((imp) =>
        imp.endsWith("src/icons/routeIcons.js")
      )
    ).toBe(true);
  }, 30_000);
});
