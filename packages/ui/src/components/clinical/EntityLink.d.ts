import type { DefineSetupFnComponent, SlotsType } from "vue";

type DefineSlotsComponent<
  Props extends Record<string, any>,
  Slots extends Record<string, any>,
  Exposed extends Record<string, any> = {},
> = DefineSetupFnComponent<Props, Record<string, any>, SlotsType<Slots>> &
  (new () => Exposed);
import type { EntityLinkNodeRef } from "./types";
export type { EntityLinkNodeRef };

export interface ParsedNodeRef {
  raw: string;
  masked: boolean;
  kind: string;
  kindLabel: string;
  id: string | null;
  version: number | null;
  maskReason: string | null;
  shortRef: string;
  displayLabel: string;
}

export const EntityLink: DefineSlotsComponent<
  {
    nodeRef?: string | EntityLinkNodeRef | null;
    entityType?: string;
    entityId?: string;
    label?: string;
    srContext?: string;
    href?: string;
    preventNavigation?: boolean;
    tabular?: boolean;
    compact?: boolean;
    showCode?: boolean;
    onPeek?: (payload: any) => void;
    onSelect?: (payload: any) => void;
  },
  {
    default?: (props: Record<string, never>) => any;
  }
>;

export function parseNodeRef(raw: string): ParsedNodeRef;
export function stripRawPermissionTokens(text: string): string;
export function registerEntityPeekHandler(
  handler: (payload: Record<string, any>) => void
): () => void;
export function openEntityPeek(
  nodeRef: string,
  context?: Record<string, any>
): boolean;
