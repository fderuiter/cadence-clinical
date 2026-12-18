import type { DefineComponent } from "vue";

export interface ClinicalTimestampProps {
  value?: string | null;
  timeZone?: string | null;
  sourceOffsetMinutes?: number | null;
  label?: string;
  occurredAt?: string | null;
  occurredTimeZone?: string | null;
  occurredOffsetMinutes?: number | null;
  occurredLabel?: string;
  recordedAt?: string | null;
  recordedTimeZone?: string | null;
  recordedOffsetMinutes?: number | null;
  recordedLabel?: string;
  locale?: string;
  includeSeconds?: boolean;
  showSourceOffset?: boolean;
  fallback?: string;
}

export const ClinicalTimestamp: DefineComponent<
  ClinicalTimestampProps,
  {},
  any
>;
