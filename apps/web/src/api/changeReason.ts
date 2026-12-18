/**
 * The reason for change on the `X-Change-Reason` header (ADR-2495).
 *
 * Fetch only accepts header values whose characters are all at most U+00FF, so a reason with a typographic
 * dash or quote, or in a non-Latin script, would throw before the request is sent. A reason that is plain
 * printable ASCII travels unchanged; any other reason travels in the RFC 8187 form `UTF-8''` followed by its
 * percent-encoded UTF-8 bytes. The services decode it with `ChangeReasonHeader` (packages/security), so the
 * audit trail stores exactly what the user typed. Encode once, where the header is set.
 */
/**
 * Re-exports shared RFC 8187 `X-Change-Reason` header primitives from `packages/ui` (ADR-2495, ADR-2551).
 */
export {
  CHANGE_REASON_HEADER,
  MINIMUM_CHANGE_REASON_LENGTH,
  encodeChangeReason,
  ensureEncodedChangeReasonHeader,
} from "ui/transport";
