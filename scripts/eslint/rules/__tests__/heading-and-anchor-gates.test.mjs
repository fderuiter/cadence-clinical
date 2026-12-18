import { describe, expect, it } from "vitest";
import {
  consistentHeadingHierarchy,
  noUnguardedFragmentLinks,
} from "../heading-and-anchor-gates.mjs";

describe("Heading hierarchy and fragment anchor ESLint gates", () => {
  it("flags unguarded <a href='#...'> links and skipped heading increments in Vue templates", async () => {
    const vueParser = await import("vue-eslint-parser");
    const { Linter } = await import("eslint");

    const linter = new Linter({ configType: "flat" });
    const config = [
      {
        files: ["**/*.vue"],
        languageOptions: { parser: vueParser.default || vueParser },
        plugins: {
          gate: {
            rules: {
              "no-unguarded-fragment-links": noUnguardedFragmentLinks,
              "consistent-heading-hierarchy": consistentHeadingHierarchy,
            },
          },
        },
        rules: {
          "gate/no-unguarded-fragment-links": "error",
          "gate/consistent-heading-hierarchy": "error",
        },
      },
    ];

    const invalidMessages = linter.verify(
      '<template><a class="skip-link" href="#main-content">Skip</a><main id="main-content"><h1>View Title</h1><h3>Skipped H2</h3></main></template>',
      config,
      { filename: "apps/web/src/views/BadView.vue" }
    );
    expect(invalidMessages.map((m) => m.ruleId)).toEqual([
      "gate/no-unguarded-fragment-links",
      "gate/consistent-heading-hierarchy",
    ]);

    const validMessages = linter.verify(
      '<template><ClinicalAnchorLink class="skip-link" target-id="main-content">Skip</ClinicalAnchorLink><main id="main-content"><h1>View Title</h1><h2>Section</h2><h3>Subsection</h3><h2>Modal</h2></main></template>',
      config,
      { filename: "apps/web/src/views/GoodView.vue" }
    );
    expect(validMessages).toEqual([]);

    const optionalIntermediateIfMessages = linter.verify(
      '<template><main><h1>View Title</h1><section v-if="showBanner"><h2>Optional Banner</h2></section><h3>Skipped When Banner Absent</h3></main></template>',
      config,
      { filename: "apps/web/src/views/OptionalIntermediateIfView.vue" }
    );
    expect(optionalIntermediateIfMessages).toHaveLength(1);
    expect(optionalIntermediateIfMessages[0].ruleId).toBe(
      "gate/consistent-heading-hierarchy"
    );
    expect(optionalIntermediateIfMessages[0].message).toContain(
      "Skipped heading level from <h1> to <h3> when a conditional branch is absent"
    );

    const partialElseMessages = linter.verify(
      '<template><main><h1>View Title</h1><section v-if="hasIntro"><h2>Intro</h2></section><section v-else><p>No intro</p></section><h3>Details</h3></main></template>',
      config,
      { filename: "apps/web/src/views/PartialElseView.vue" }
    );
    expect(partialElseMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const mutuallyExclusiveTabMessages = linter.verify(
      "<template><div><h2>Pipeline</h2><div v-if=\"tab === 'domains'\"><h3>Domains</h3></div><div v-if=\"tab === 'define_xml'\"><h4>VLM Summary</h4></div></div></template>",
      config,
      { filename: "apps/web/src/components/TabSkipConsole.vue" }
    );
    expect(mutuallyExclusiveTabMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const vShowOptionalMessages = linter.verify(
      '<template><main><h1>View Title</h1><h2 v-show="isExpanded">Collapsible Section</h2><h3>Subsection</h3></main></template>',
      config,
      { filename: "apps/web/src/views/VShowSkipView.vue" }
    );
    expect(vShowOptionalMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const optionalRootHeadingMessages = linter.verify(
      '<template><section><h2 v-if="title">{{ title }}</h2><h3>Subsection</h3></section></template>',
      config,
      { filename: "apps/web/src/components/OptionalRootSection.vue" }
    );
    expect(optionalRootHeadingMessages.map((m) => m.ruleId)).toEqual([
      "gate/consistent-heading-hierarchy",
    ]);

    const exhaustiveElseValidMessages = linter.verify(
      '<template><main><h1>View Title</h1><h2 v-if="isAdmin">Admin Section</h2><h2 v-else-if="isMonitor">Monitor Section</h2><h2 v-else>Standard Section</h2><h3>Details</h3></main></template>',
      config,
      { filename: "apps/web/src/views/ExhaustiveBranchesView.vue" }
    );
    expect(exhaustiveElseValidMessages).toEqual([]);
  });
});
