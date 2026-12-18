import type { DefineComponent } from "vue";

export const ClinicalContextBar: DefineComponent<
  {
    studiesLabel?: string;
    studiesTo?: string | Record<string, any>;
    studyCode?: string;
    studyTo?: string | Record<string, any>;
    siteCode?: string;
    siteLabelPrefix?: string;
    siteTo?: string | Record<string, any>;
    participantCode?: string;
    participantTo?: string | Record<string, any>;
    currentLabel?: string;
    ariaLabel?: string;
  },
  {},
  any
>;
