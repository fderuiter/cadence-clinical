export interface PendingOfflineConsent {
  readonly idempotencyKey: string;
  readonly consentRevision: string;
  readonly capturedAt: string;
  readonly expiresAt: string;
  readonly submission: Readonly<Record<string, unknown>>;
}

export interface OfflineConsentConfirmation {
  readonly idempotencyKey: string;
  readonly consentRevision: string;
  readonly confirmedAt: string;
}

/**
 * The participant queue is scoped to the authenticated participant and consent revision.
 * Implementations must encrypt clinical payloads before persistence using a protected key,
 * enforce a short retention window, and purge expired or out-of-scope entries without
 * returning clinical content. Retry with the original idempotency key and recheck scope
 * server-side on each request. Audit lifecycle events using metadata only.
 */
export interface OfflineConsentQueuePort {
  /** Enqueue before announcing offline capture; retrying the same command is idempotent. */
  enqueue(command: PendingOfflineConsent): Promise<void>;

  /** Return unexpired commands for the currently authorized participant scope only. */
  pending(): Promise<readonly PendingOfflineConsent[]>;

  /** Verify a matching server confirmation and immediately wipe its command from storage. */
  confirm(confirmation: OfflineConsentConfirmation): Promise<void>;
}
