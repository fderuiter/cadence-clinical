export interface ClinicalFieldProps {
  id: string;
  label: string;
  error?: string;
  disabled?: boolean;
  required?: boolean;
}

export interface ClinicalCodeOption {
  readonly code: string;
  readonly label: string;
  readonly disabled?: boolean;
}

export type ClinicalProduct =
  "blueprint" | "folio" | "atlas" | "beacon" | "assure";

/** A time draft includes precision and always preserves the entered local value. */
export interface ClinicalTimeFieldProps extends ClinicalFieldProps {
  modelValue: { text: string; precision: "hour" | "minute" | "second" } | null;
}

export interface ClinicalRepeatGroupProps {
  label: string;
  rows: readonly { key: string; label: string }[];
  canAdd: boolean;
}

export interface ClinicalQueryIndicatorProps {
  label: string;
  status: "open" | "answered" | "closed";
}

export interface ClinicalFormRendererProps {
  label: string;
  protocolRevision: string;
  fields: readonly {
    key: string;
    label: string;
    kind: "text" | "numeric" | "date" | "coded";
  }[];
}
