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

export function registerEntityPeekHandler(
  handler: ((payload: Record<string, any>) => void) | null
): () => void;

export function invokeEntityPeekHandler(payload: Record<string, any>): boolean;

export function parseNodeRef(raw: string): ParsedNodeRef;
export function stripRawPermissionTokens(text: string): string;
export function openEntityPeek(
  nodeRef: string,
  context?: Record<string, any>
): boolean;
