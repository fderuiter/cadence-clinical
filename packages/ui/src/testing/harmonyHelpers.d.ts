export const UI_PACKAGE_ROOT: string;

export function walkFiles(
  dir: string,
  extensions: readonly string[],
  ignoreDirs?: ReadonlySet<string>
): string[];

export interface HtmlTagBlock {
  attrs: string;
  body: string;
}

export function extractHtmlTagBlocks(
  raw: string,
  tagName: string
): HtmlTagBlock[];

export function extractSfcTemplate(raw: string): string;

export function parseCssBlockVars(
  cssText: string,
  blockSelector: string | RegExp
): Record<string, string>;

export function resolveVar(
  name: string,
  themeMap: Record<string, string>,
  seen?: Set<string>
): string | null;

export function hexToRgb(hex: string): [number, number, number];

export function relativeLuminance(rgb: [number, number, number]): number;

export function contrastRatio(hexA: string, hexB: string): number;

export function extractVarUsagesWithoutFallback(text: string): string[];

export function parseRuleProps(
  cssText: string,
  selectorRegex: RegExp
): Record<string, string> | null;

export function resolveCssColorExpr(
  expr: string | null | undefined,
  themeMap: Record<string, string>
): string | null;

export function collectDefinedCssVars(cssText: string): Set<string>;

export function extractScannableColorSegments(
  filePath: string,
  raw: string
): string[];

export function findHardcodedColorLiterals(
  sourceFiles: string[],
  baseDir: string
): string[];

export interface UiDesignTokensSnapshot {
  tokensCss: string;
  responsiveCss: string;
  lightTheme: Record<string, string>;
  darkOverrides: Record<string, string>;
  darkTheme: Record<string, string>;
  autoDarkOverrides: Record<string, string>;
  autoDarkTheme: Record<string, string>;
  uiDefinedVars: Set<string>;
}

export function loadUiDesignTokens(): UiDesignTokensSnapshot;
