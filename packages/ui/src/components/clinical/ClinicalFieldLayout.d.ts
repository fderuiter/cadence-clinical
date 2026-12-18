import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export const ClinicalFieldLayout: DefineSlotsComponent<
  {
    id: string;
    label: string;
    query?: any;
    gridSpan?: number | string;
    error?: string | null;
    attributes?: Record<string, any>;
    tag?: string;
    extraClass?: string;
    labelClass?: string | any[] | Record<string, boolean>;
    canManageQueries?: boolean;
    queryLabel?: string;
    density?: "comfortable" | "compact" | string;
    required?: boolean;
    hint?: string;
    hideLabel?: boolean;
    showQueryFlag?: boolean;
  },
  {
    default?: (props: {
      id: string;
      error?: string | null;
      errorId: string;
      hintId?: string;
      describedBy?: string;
      hasError: boolean;
    }) => any;
    "after-input"?: (props: Record<string, never>) => any;
  }
>;
