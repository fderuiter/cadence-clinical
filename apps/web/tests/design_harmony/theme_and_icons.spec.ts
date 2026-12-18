import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
  findHardcodedColorLiterals,
  parseRuleProps,
  walkFiles,
} from "ui/vitest";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, "../..");
const webSrcDir = path.join(appRoot, "src");

describe("apps/web Design System Harmony — Theme Bootstrap, Color Literals & Icons", () => {
  it("separates neutral primary ink (--text-main) from interactive brand blue (--primary) on AppShell and StudyCanvasView", () => {
    const appShell = fs.readFileSync(
      path.join(webSrcDir, "components/AppShell.vue"),
      "utf-8"
    );
    const studyCanvasPath = path.join(webSrcDir, "views/StudyCanvasView.vue");
    const studyCanvasRaw = fs.readFileSync(studyCanvasPath, "utf-8");
    const studyCanvasExternalCss = Array.from(
      studyCanvasRaw.matchAll(
        /<style\b[^>]*\bsrc=["']([^"']+)["'][^>]*><\/style>/gi
      ),
      (m) =>
        fs.readFileSync(
          path.resolve(path.dirname(studyCanvasPath), m[1]),
          "utf-8"
        )
    ).join("\n");
    const studyCanvas = `${studyCanvasRaw}\n${studyCanvasExternalCss}`;

    const appShellRule = parseRuleProps(appShell, /\.app-shell\s*\{/);
    expect(appShellRule).not.toBeNull();
    expect(appShellRule!.color).toBe("var(--text-main)");

    const canvasRule = parseRuleProps(studyCanvas, /\.canvas\s*\{/);
    expect(canvasRule).not.toBeNull();
    expect(canvasRule!.color).toBe("var(--text-main)");
  });

  it("maintains zero hardcoded #hex, rgb(), rgba(), hsl(), or hsla() color literals across apps/web/src", () => {
    const sourceFiles = walkFiles(webSrcDir, [".vue", ".js", ".ts", ".css"]);
    expect(findHardcodedColorLiterals(sourceFiles, appRoot)).toEqual([]);
  });

  it("eliminates surface-as-text rules and wires pre-paint same-origin theme-bootstrap.js + ClinicalThemeToggle + viewport-fit=cover in apps/web", () => {
    const surfaceAsTextPattern =
      /(?<![-\w])color\s*:\s*var\(--semantic-color-surface\)/;

    const aiLabelCss = fs.readFileSync(
      path.join(webSrcDir, "components/ai/AiLabel.vue"),
      "utf-8"
    );
    expect(aiLabelCss).toContain("var(--semantic-color-text-on-ai)");
    expect(aiLabelCss).not.toMatch(surfaceAsTextPattern);

    const digitizationVue = fs.readFileSync(
      path.join(webSrcDir, "views/ProtocolDigitizationView.vue"),
      "utf-8"
    );
    expect(digitizationVue).toContain("var(--semantic-color-text-on-status)");
    expect(digitizationVue).not.toMatch(surfaceAsTextPattern);

    const binderVue = fs.readFileSync(
      path.join(webSrcDir, "components/etmf/TmfBinderTree.vue"),
      "utf-8"
    );
    expect(binderVue).toContain("var(--semantic-color-text-on-primary)");
    expect(binderVue).not.toMatch(surfaceAsTextPattern);

    const html = fs.readFileSync(path.join(appRoot, "index.html"), "utf-8");
    expect(html, "apps/web/index.html must declare viewport-fit=cover").toMatch(
      /<meta\s+[^>]*name=["']viewport["'][^>]*content=["'][^"']*viewport-fit=cover[^"']*["']/i
    );
    expect(html).toMatch(
      /<head>[\s\S]*<script src="%BASE_URL%theme-bootstrap\.js"><\/script>[\s\S]*<\/head>/
    );
    const inlineScripts = [
      ...html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi),
    ].filter(([, attrs, body]) => !/\bsrc=/.test(attrs) || body.trim());
    expect(inlineScripts).toEqual([]);

    const appShell = fs.readFileSync(
      path.join(webSrcDir, "components/AppShell.vue"),
      "utf-8"
    );
    expect(appShell).toContain("ClinicalThemeToggle");
  });

  it("eliminates Unicode emojis and makeLucideIcon across apps/web", () => {
    const emojiRe =
      /\p{Extended_Pictographic}|\p{Regional_Indicator}|[#*0-9]\uFE0F?\u20E3|\u20E3/gu;
    const skipDirs = new Set([
      "node_modules",
      "dist",
      "coverage",
      "playwright-report",
      "test-results",
    ]);

    const files = walkFiles(
      appRoot,
      [".vue", ".ts", ".js", ".mjs", ".cjs", ".css", ".html", ".svg", ".json"],
      skipDirs
    );
    const emojiViolations: string[] = [];
    const helperViolations: string[] = [];
    for (const f of files) {
      const rel = path.relative(appRoot, f).split(path.sep).join("/");
      const text = fs.readFileSync(f, "utf8");
      emojiRe.lastIndex = 0;
      if (emojiRe.test(text)) emojiViolations.push(rel);
      if (
        rel !== "tests/design_harmony/theme_and_icons.spec.ts" &&
        text.includes("make" + "LucideIcon")
      ) {
        helperViolations.push(rel);
      }
    }
    expect(emojiViolations).toEqual([]);
    expect(helperViolations).toEqual([]);
  });
});
