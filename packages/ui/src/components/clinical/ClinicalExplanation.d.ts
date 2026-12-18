import type { DefineComponent } from "vue";

export const ClinicalExplanation: DefineComponent<
  {
    explanation?: Record<string, any> | null;
    fallbackReason?: string;
    code?: string;
    compact?: boolean;
    onPeek?: (payload: any) => void;
  },
  {},
  any
>;
