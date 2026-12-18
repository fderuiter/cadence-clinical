import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);
import type { EntityLinkNodeRef } from "./types";

export interface ClinicalRecordCardField {
  key: string;
  label: string;
  value?: any;
  mono?: boolean;
  numeric?: boolean;
  align?: "left" | "right" | "center" | string;
  fullWidth?: boolean;
}

export const ClinicalRecordCard: DefineSlotsComponent<
  {
    density?: "compact" | "comfortable" | "touch" | string;
    identifier?: string;
    nodeRef?: string | EntityLinkNodeRef | null;
    title?: string;
    subtitle?: string;
    status?: string;
    fields?: ClinicalRecordCardField[];
    masked?: boolean;
    maskedMessage?: string;
    selected?: boolean;
    interactive?: boolean;
    cardId?: string;
    cardClass?: string | any[] | Record<string, boolean>;
    cardAttrs?: Record<string, any> | null;
    onSelect?: (event: Event) => void;
    "onCard-click"?: (event: Event) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
    select?: (props: Record<string, never>) => any;
    identifier?: (props: Record<string, never>) => any;
    title?: (props: Record<string, never>) => any;
    subtitle?: (props: Record<string, never>) => any;
    status?: (props: Record<string, never>) => any;
    masked?: (props: Record<string, never>) => any;
    "after-body"?: (props: Record<string, never>) => any;
    footer?: (props: Record<string, never>) => any;
    actions?: (props: Record<string, never>) => any;
    [fieldSlot: `field-${string}`]: (props: {
      field: ClinicalRecordCardField;
      value: any;
    }) => any;
  }
>;
