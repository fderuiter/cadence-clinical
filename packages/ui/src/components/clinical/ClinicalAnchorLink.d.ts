import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);

export interface ClinicalAnchorLinkActivatePayload {
  targetId: string;
  href: string;
  event: MouseEvent;
}

export const ClinicalAnchorLink: DefineSlotsComponent<
  {
    href: string;
    scrollIfOffscreen?: boolean;
    fallbackTargets?: Array<
      string | HTMLElement | (() => HTMLElement | null) | null | undefined
    >;
    onActivate?: (payload: ClinicalAnchorLinkActivatePayload) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
  }
>;
