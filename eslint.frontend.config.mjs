import tseslint from "typescript-eslint";
import vue from "eslint-plugin-vue";
import vueParser from "vue-eslint-parser";
import cadence from "./tools/eslint-plugin-cadence/index.mjs";

const storage = ["localStorage", "sessionStorage", "indexedDB"];
const eventBuses = ["EventBus", "eventBus", "$bus", "$eventBus"];
const storageProperties = [...storage, ...eventBuses].map((property) => ({
  property,
  message:
    "Use an application port for persistence and typed Vue contracts for events.",
}));
const eventPackages = [
  "mitt",
  "eventemitter3",
  "tiny-emitter",
  "events",
  "node:events",
];
const transportPackages = ["axios", "openapi-fetch", "ky", "ofetch"];
const deepWatch = {
  selector:
    "CallExpression:matches([callee.name='watch'], [callee.property.name='watch']) > ObjectExpression.arguments > Property:matches([key.name='deep'], [key.value='deep'])[value.value=true]",
  message: "Watch specific reactive inputs instead of enabling deep watching.",
};
const sfcPolicy = {
  rules: {
    "require-script-setup": {
      meta: {
        schema: [],
        messages: { required: 'Include a <script setup lang="ts"> block.' },
      },
      create(context) {
        return {
          Program(node) {
            const document =
              context.sourceCode.parserServices.getDocumentFragment();
            const scripts = document.children.filter(
              (child) => child.type === "VElement" && child.name === "script"
            );
            if (
              scripts.length !== 1 ||
              !scripts[0].startTag.attributes.some(
                (attr) => !attr.directive && attr.key.name === "setup"
              )
            ) {
              context.report({
                node: scripts[0]?.startTag ?? node,
                messageId: "required",
              });
            }
          },
        };
      },
    },
  },
};
const restrictions = {
  "no-restricted-globals": ["error", "watchEffect", ...storage, ...eventBuses],
  "no-restricted-properties": [
    "error",
    ...storageProperties,
    { property: "watchEffect" },
  ],
  "no-restricted-imports": [
    "error",
    {
      paths: [{ name: "vue", importNames: ["watchEffect"] }, ...eventPackages],
    },
  ],
};

export default [
  {
    ignores: [
      "**/node_modules/**",
      "**/dist/**",
      "**/coverage/**",
      "apps/web/src/api/generated/**",
      "apps/web/src/api/types.ts",
      "packages/ui/src/components/**/*.d.ts",
      "**/mockServiceWorker.js",
    ],
  },
  {
    files: ["**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}"],
    languageOptions: {
      parser: tseslint.parser,
      parserOptions: {
        ecmaVersion: "latest",
        sourceType: "module",
        ecmaFeatures: { jsx: true },
      },
    },
    linterOptions: {
      noInlineConfig: true,
      reportUnusedDisableDirectives: "off",
    },
    plugins: { cadence, "@typescript-eslint": tseslint.plugin },
    rules: {
      "@typescript-eslint/no-explicit-any": "error",
      "@typescript-eslint/ban-ts-comment": [
        "error",
        {
          "ts-ignore": "allow-with-description",
          "ts-expect-error": "allow-with-description",
          "ts-nocheck": true,
          minimumDescriptionLength: 12,
        },
      ],
      "max-lines": ["error", { max: 300 }],
      complexity: ["error", { max: 12 }],
      "cadence/no-hardcoded-permissions": "error",
      "cadence/no-server-state-in-pinia": "error",
      "cadence/no-unapproved-form-control": "error",
      "cadence/no-raw-identifier-display": "error",
    },
  },
  {
    files: [
      "apps/{web,subject-portal}/src/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}",
      "packages/ui/src/{clinical,workflows}/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}",
    ],
    ignores: ["**/*.{spec,test}.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}"],
    rules: {
      ...restrictions,
      "no-restricted-syntax": ["error", deepWatch],
    },
  },
  {
    files: ["apps/subject-portal/src/infrastructure/offline-queue.ts"],
    rules: {
      "no-restricted-globals": ["error", "watchEffect", ...eventBuses],
      "no-restricted-properties": [
        "error",
        ...eventBuses.map((property) => ({ property })),
      ],
    },
  },
  {
    files: [
      "apps/{web,subject-portal}/src/**/components/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}",
      "packages/ui/src/clinical/**/*.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}",
    ],
    ignores: ["**/*.{spec,test}.{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}"],
    rules: {
      "no-restricted-globals": [
        "error",
        "watchEffect",
        ...storage,
        ...eventBuses,
        "fetch",
        "axios",
        "XMLHttpRequest",
      ],
      "no-restricted-properties": [
        "error",
        ...storageProperties,
        { property: "watchEffect" },
        { property: "fetch" },
        { property: "axios" },
      ],
      "no-restricted-imports": [
        "error",
        {
          paths: [
            { name: "vue", importNames: ["watchEffect"] },
            ...eventPackages,
            ...transportPackages,
          ],
          patterns: [
            {
              regex: "(?:^|/)api(?:/|$)",
              message: "Request data through a composable.",
            },
          ],
        },
      ],
    },
  },
  {
    files: ["**/*.vue"],
    languageOptions: {
      parser: vueParser,
      parserOptions: { parser: tseslint.parser },
    },
    plugins: { vue, "frontend-sfc": sfcPolicy },
    rules: {
      "frontend-sfc/require-script-setup": "error",
      "vue/component-api-style": ["error", ["script-setup"]],
      "vue/block-lang": ["error", { script: { lang: "ts" } }],
      "vue/define-props-declaration": ["error", "type-based"],
      "vue/define-emits-declaration": ["error", "type-based"],
      "vue/require-prop-types": "error",
      "vue/require-explicit-emits": "error",
      "vue/no-v-html": "error",
      "no-restricted-syntax": [
        "error",
        {
          selector:
            "CallExpression[callee.name='defineOptions'] > ObjectExpression.arguments > Property[key.name='mixins'], CallExpression[callee.name='defineOptions'] > ObjectExpression.arguments > Property[key.name='extends']",
          message: "Compose behavior through typed composables.",
        },
        deepWatch,
      ],
    },
  },
];
