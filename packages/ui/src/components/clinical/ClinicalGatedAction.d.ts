import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export const ClinicalGatedAction: DefineSlotsComponent<
  {
    permitted?: boolean;
    explanation?: Record<string, any> | null;
    reason?: string;
    code?: string;
    label?: string;
    whyLabel?: string;
    inline?: boolean;
    defaultExpanded?: boolean;
    onAction?: () => void;
    onPeek?: (payload: any) => void;
  },
  {
    default?: (props: {
      disabled: boolean;
      permitted: boolean;
      ariaDisabled?: "true";
      explanationId?: string;
    }) => any;
  }
>;
