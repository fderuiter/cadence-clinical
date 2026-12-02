import type {
  OfflineConsentConfirmation,
  OfflineConsentQueuePort,
  PendingOfflineConsent,
} from "./offline-queue";

export interface OfflineQueueEncryptedStoragePort {
  readEncrypted(scopeKey: string): Promise<string | null>;
  writeEncrypted(scopeKey: string, ciphertext: string): Promise<void>;
  removeEncrypted(scopeKey: string): Promise<void>;
}

export interface OfflineQueueCipherPort {
  encrypt(plaintext: string): Promise<string>;
  decrypt(ciphertext: string): Promise<string>;
}

export interface OfflineQueueAuditEvent {
  readonly eventType:
    | "enqueued"
    | "replayed"
    | "confirmed_and_wiped"
    | "purged_expired"
    | "denied_scope_or_consent";
  readonly idempotencyKey: string;
  readonly consentRevision: string;
  readonly occurredAt: string;
  readonly statusCode?: number;
  readonly reasonCode?: string;
}

export interface OfflineSubmissionReplayResponse {
  readonly status: number;
  readonly confirmation?: OfflineConsentConfirmation;
  readonly reasonCode?: string;
}

export interface OfflineSubmissionTransportPort {
  submitOfflineEnvelope(envelope: {
    readonly idempotencyKey: string;
    readonly consentRevision: string;
    readonly participantKey: string;
    readonly capturedAtUtc: string;
    readonly payloadHash: string;
    readonly locale: string;
  }): Promise<OfflineSubmissionReplayResponse>;
}

export interface OfflineQueueSyncOptions {
  readonly participantKey: string;
  readonly locale?: string;
  readonly storage: OfflineQueueEncryptedStoragePort;
  readonly cipher: OfflineQueueCipherPort;
  readonly transport: OfflineSubmissionTransportPort;
  readonly nowIso?: () => string;
  readonly onAuditEvent?: (event: OfflineQueueAuditEvent) => void;
}

export interface OfflineQueueSyncSummary {
  readonly confirmedKeys: readonly string[];
  readonly deniedKeys: readonly string[];
  readonly deferredKeys: readonly string[];
}

interface StoredQueueEnvelope {
  readonly participantKey: string;
  readonly entries: readonly PendingOfflineConsent[];
}

function stablePayloadHash(
  submission: Readonly<Record<string, unknown>>
): string {
  const canonical = JSON.stringify(
    Object.keys(submission)
      .sort()
      .reduce<Record<string, unknown>>(
        (acc, key) => ({ ...acc, [key]: submission[key] }),
        {}
      )
  );
  let hash = 0x811c9dc5;
  for (let i = 0; i < canonical.length; i += 1) {
    hash ^= canonical.charCodeAt(i);
    hash = Math.imul(hash, 16777619);
  }
  return `fnv1a-${(hash >>> 0).toString(16).padStart(8, "0")}`;
}

export function createBeaconOfflineConsentQueue(
  options: OfflineQueueSyncOptions
): OfflineConsentQueuePort & {
  replayPending(): Promise<OfflineQueueSyncSummary>;
} {
  const scopeKey = `beacon.offline.queue.${options.participantKey}`;
  const locale = options.locale ?? "en-US";
  const nowIso = options.nowIso ?? (() => new Date().toISOString());
  const emit = (event: OfflineQueueAuditEvent): void =>
    options.onAuditEvent?.(event);

  async function persist(
    entries: readonly PendingOfflineConsent[]
  ): Promise<void> {
    if (entries.length === 0) {
      await options.storage.removeEncrypted(scopeKey);
      return;
    }
    const envelope: StoredQueueEnvelope = {
      participantKey: options.participantKey,
      entries,
    };
    await options.storage.writeEncrypted(
      scopeKey,
      await options.cipher.encrypt(JSON.stringify(envelope))
    );
  }

  async function load(): Promise<PendingOfflineConsent[]> {
    const raw = await options.storage.readEncrypted(scopeKey);
    if (!raw) return [];
    const parsed = JSON.parse(
      await options.cipher.decrypt(raw)
    ) as StoredQueueEnvelope;
    if (
      parsed.participantKey !== options.participantKey ||
      !Array.isArray(parsed.entries)
    ) {
      await options.storage.removeEncrypted(scopeKey);
      return [];
    }
    const nowMs = Date.parse(nowIso());
    const active: PendingOfflineConsent[] = [];
    for (const entry of parsed.entries) {
      if (Date.parse(entry.expiresAt) <= nowMs) {
        emit({
          eventType: "purged_expired",
          idempotencyKey: entry.idempotencyKey,
          consentRevision: entry.consentRevision,
          occurredAt: nowIso(),
        });
      } else {
        active.push(entry);
      }
    }
    if (active.length !== parsed.entries.length) await persist(active);
    return active;
  }

  async function enqueue(command: PendingOfflineConsent): Promise<void> {
    const entries = await load();
    if (
      entries.some(
        (i) =>
          i.idempotencyKey === command.idempotencyKey &&
          i.consentRevision === command.consentRevision
      )
    ) {
      return;
    }
    entries.push(command);
    await persist(entries);
    emit({
      eventType: "enqueued",
      idempotencyKey: command.idempotencyKey,
      consentRevision: command.consentRevision,
      occurredAt: nowIso(),
    });
  }

  async function confirm(
    confirmation: OfflineConsentConfirmation
  ): Promise<void> {
    const entries = await load();
    if (
      !entries.some(
        (i) =>
          i.idempotencyKey === confirmation.idempotencyKey &&
          i.consentRevision === confirmation.consentRevision
      )
    ) {
      throw new Error(
        `Offline confirmation mismatch for idempotencyKey '${confirmation.idempotencyKey}'.`
      );
    }
    await persist(
      entries.filter((i) => i.idempotencyKey !== confirmation.idempotencyKey)
    );
    emit({
      eventType: "confirmed_and_wiped",
      idempotencyKey: confirmation.idempotencyKey,
      consentRevision: confirmation.consentRevision,
      occurredAt: confirmation.confirmedAt,
    });
  }

  async function replayPending(): Promise<OfflineQueueSyncSummary> {
    const entries = await load();
    const confirmedKeys: string[] = [];
    const deniedKeys: string[] = [];
    const deferredKeys: string[] = [];
    for (const entry of entries) {
      emit({
        eventType: "replayed",
        idempotencyKey: entry.idempotencyKey,
        consentRevision: entry.consentRevision,
        occurredAt: nowIso(),
      });
      const response = await options.transport.submitOfflineEnvelope({
        idempotencyKey: entry.idempotencyKey,
        consentRevision: entry.consentRevision,
        participantKey: options.participantKey,
        capturedAtUtc: entry.capturedAt,
        payloadHash: stablePayloadHash(entry.submission),
        locale,
      });
      if (
        response.status >= 200 &&
        response.status < 300 &&
        response.confirmation
      ) {
        await confirm(response.confirmation);
        confirmedKeys.push(entry.idempotencyKey);
      } else if (response.status === 403 || response.status === 409) {
        await persist(
          (await load()).filter(
            (i) => i.idempotencyKey !== entry.idempotencyKey
          )
        );
        deniedKeys.push(entry.idempotencyKey);
        emit({
          eventType: "denied_scope_or_consent",
          idempotencyKey: entry.idempotencyKey,
          consentRevision: entry.consentRevision,
          occurredAt: nowIso(),
          statusCode: response.status,
          reasonCode: response.reasonCode ?? "CONSENT_OR_ELIGIBILITY_DENIED",
        });
      } else {
        deferredKeys.push(entry.idempotencyKey);
      }
    }
    return { confirmedKeys, deniedKeys, deferredKeys };
  }

  return { enqueue, pending: load, confirm, replayPending };
}

export function createParticipantPortalOfflineTransport(
  fetchImpl: typeof fetch = fetch,
  baseUrl = "",
  getParticipantToken?: () => string | null
): OfflineSubmissionTransportPort {
  return {
    async submitOfflineEnvelope(envelope) {
      const token = getParticipantToken?.();
      const headers: Record<string, string> = {
        "Content-Type": "application/json",
        "X-Idempotency-Key": envelope.idempotencyKey,
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      };
      const response = await fetchImpl(
        `${baseUrl}/api/v1/participant/offline-submissions`,
        {
          method: "POST",
          headers,
          body: JSON.stringify(envelope),
        }
      );
      if (response.ok) {
        const body = (await response.json()) as {
          idempotencyKey: string;
          consentRevision: string;
          confirmedAtUtc: string;
        };
        return {
          status: response.status,
          confirmation: {
            idempotencyKey: body.idempotencyKey,
            consentRevision: body.consentRevision,
            confirmedAt: body.confirmedAtUtc,
          },
        };
      }
      const reasonCode = await response
        .json()
        .then((b: { code?: string; title?: string }) => b.code ?? b.title)
        .catch(() => undefined);
      return { status: response.status, reasonCode };
    },
  };
}
