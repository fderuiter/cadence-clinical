import { RuleTester } from "eslint";
import tsParser from "@typescript-eslint/parser";
import { describe, it } from "vitest";
import vueParser from "vue-eslint-parser";
import cadence from "./index.mjs";

RuleTester.describe = describe;
RuleTester.it = it;
RuleTester.itOnly = it.only;

const script = new RuleTester({ languageOptions: { parser: tsParser } });
const vue = new RuleTester({
  languageOptions: { parser: vueParser, parserOptions: { parser: tsParser } },
});
const moduleComponent = "apps/web/src/modules/folio/components/VisitForm.vue";
const piniaStore = "apps/web/src/stores/preferences.ts";
const field = (contents, filename = moduleComponent) => ({
  filename,
  code: `<template><div>${contents}</div></template>`,
});
const invalid = (item) => ({ ...item, errors: [{ messageId: "forbidden" }] });

script.run(
  "no-hardcoded-permissions",
  cadence.rules["no-hardcoded-permissions"],
  {
    valid: [
      "grants.canEdit && action()",
      "button.setAttribute('role', 'tab')",
      "if (capabilities.includes('form:sign')) sign()",
    ],
    invalid: [
      invalid({ code: "role === 'PI'" }),
      invalid({ code: "if (caller.hasRole(requiredRole)) proceed()" }),
      invalid({ code: "user.roles.includes('CRA')" }),
      invalid({ code: "['PI', 'CRC'].includes(user.role)" }),
      invalid({ code: "switch (caller.roleCode) { case 'PI': sign() }" }),
    ],
  }
);

vue.run(
  "no-hardcoded-permissions template",
  cadence.rules["no-hardcoded-permissions"],
  {
    valid: [field('<button v-if="grants.save">Save</button>')],
    invalid: [invalid(field("<button v-if=\"role === 'PI'\">Sign</button>"))],
  }
);

script.run(
  "no-server-state-in-pinia",
  cadence.rules["no-server-state-in-pinia"],
  {
    valid: [
      {
        filename: piniaStore,
        code: "defineStore('preferences', { state: () => ({ density: 'compact', shortcuts: [] }) })",
      },
      "const load = () => fetch('/forms')",
      "import { useStore } from 'pinia'; const rows = ref([])",
    ],
    invalid: [
      invalid({
        filename: piniaStore,
        code: "import { api } from '@/api/client'",
      }),
      invalid({
        filename: piniaStore,
        code: "const read = () => fetch('/forms')",
      }),
      invalid({
        code: "import { defineStore as makeStore } from 'pinia'; const useClinical = makeStore('clinical', () => ({ studies: ref([]) }))",
      }),
      invalid({
        filename: piniaStore,
        code: "const payload: Array<ObservationDto> = []",
      }),
      invalid({
        filename: piniaStore,
        code: "const read = () => import('../api/client')",
      }),
    ],
  }
);

vue.run(
  "no-unapproved-form-control",
  cadence.rules["no-unapproved-form-control"],
  {
    valid: [
      field("<ClinicalTextField />"),
      field("<input />", "packages/ui/src/clinical/ClinicalTextField.vue"),
    ],
    invalid: [
      invalid(field("<input />")),
      invalid(field("<select></select>")),
      invalid(field("<textarea></textarea>")),
      invalid(field("<component is='input' />")),
      invalid(field("<component :is=\"'select'\" />")),
    ],
  }
);

vue.run(
  "no-raw-identifier-display",
  cadence.rules["no-raw-identifier-display"],
  {
    valid: [
      field("<EntityLink>{{ study.id }}</EntityLink>"),
      field(
        "<RecordPanel><template #technical-id>{{ studyId }}</template></RecordPanel>"
      ),
      field('<p :data-study-id="studyId">{{ study.label }}</p>'),
      field('<p>{{ studyId ? study.label : "Study unavailable" }}</p>'),
    ],
    invalid: [
      invalid(field("<p>{{ row.studyId }}</p>")),
      invalid(field("<p>{{ row.tableName }}</p>")),
      invalid(field("<p>Record 13476832-b20d-4056-acb1-3ff093249f31</p>")),
      invalid(field("<p>core.observations</p>")),
      invalid(field('<p :aria-label="entityId">Study record</p>')),
      invalid(field("<p>{{ `Record ${studyId}` }}</p>")),
    ],
  }
);
