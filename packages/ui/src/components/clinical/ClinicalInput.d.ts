import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export interface ClinicalSelectOption {
  value: string | number;
  label?: string;
  disabled?: boolean;
}

export const ClinicalInput: DefineSlotsComponent<
  {
    id: string;
    label: string;
    modelValue?: string | number;
    type?: string;
    as?: "input" | "select" | "textarea" | string;
    options?: Array<ClinicalSelectOption | string | number> | null;
    placeholder?: string;
    disabled?: boolean;
    readonly?: boolean;
    required?: boolean;
    density?: "comfortable" | "compact" | string;
    hint?: string;
    hideLabel?: boolean;
    showQueryFlag?: boolean;
    rows?: number | string;
    min?: number | string | null;
    max?: number | string | null;
    step?: number | string | null;
    maxlength?: number | string | null;
    autocomplete?: string;
    inputmode?: string;
    tabularNums?: boolean;
    list?: string;
    name?: string;
    ariaLabel?: string;
    ariaDescribedby?: string;
    extraClass?: string;
    labelClass?: string | any[] | Record<string, boolean>;
    controlClass?: string | any[] | Record<string, boolean>;
    controlAttrs?: Record<string, any>;
    query?: any;
    gridSpan?: number | string;
    error?: string | null;
    attributes?: Record<string, any>;
    canManageQueries?: boolean;
    queryLabel?: string;
    "onUpdate:modelValue"?: (value: any) => void;
    onInput?: (value: any, event?: Event) => void;
    onChange?: (value: any, target?: HTMLElement) => void;
    onBlur?: (event: FocusEvent) => void;
    onKeydown?: (event: KeyboardEvent) => void;
    onKeyup?: (event: KeyboardEvent) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
    "after-input"?: (props: Record<string, never>) => any;
  }
>;
