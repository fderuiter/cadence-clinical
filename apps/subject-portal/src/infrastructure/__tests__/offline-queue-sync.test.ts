import { describe, expect, it, vi } from "vitest";
import {
  createBeaconOfflineConsentQueue,
  createParticipantPortalOfflineTransport,
  type OfflineQueueAuditEvent,
  type OfflineQueueCipherPort,
  type OfflineQueueEncryptedStoragePort,
  type OfflineSubmissionTransportPort,
} from "../offline-queue-sync";
import type { PendingOfflineConsent } from "../offline-queue";

function createMemoryEncryptedStorage(): OfflineQueueEncryptedStoragePort & {
  dump(): Map<string, string>;
} {
  const store = new Map<string, string>();
  return {
    async readEncrypted(scopeKey) {
      return store.get(scopeKey) ?? null;
    },
    async writeEncrypted(scopeKey, ciphertext) {
      store.set(scopeKey, ciphertext);
    },
    async removeEncrypted(scopeKey) {
      store.delete(scopeKey);
    },
    dump() {
      return store;
    },
  };
}

function createPrefixCipher(): OfflineQueueCipherPort {
  return {
    async encrypt(plaintext) {
      const bytes = new TextEncoder().encode(plaintext);
      let binary = "";
      for (const byte of bytes) {
        binary += String.fromCharCode(byte);
      }
      return `enc:v1:${btoa(binary)}`;
    },
    async decrypt(ciphertext) {
      if (!ciphertext.startsWith("enc:v1:")) {
        throw new Error("Invalid ciphertext envelope");
      }
      const binary = atob(ciphertext.slice("enc:v1:".length));
      const bytes = Uint8Array.from(binary, (char) => char.charCodeAt(0));
      return new TextDecoder().decode(bytes);
    },
  };
}

function makeCommand(
  overrides: Partial<PendingOfflineConsent> = {}
): PendingOfflineConsent {
  return {
    idempotencyKey: "idem-001",
    consentRevision: "v2.0",
    capturedAt: "2026-12-01T10:00:00.000Z",
    expiresAt: "2026-12-02T10:00:00.000Z",
    submission: {
      questionnaireCode: "PRO-DAILY-PAIN",
      painScore: 4,
    },
    ...overrides,
  };
}

describe("createBeaconOfflineConsentQueue", () => {
  it("enqueues idempotently with encrypted storage and wipes immediately on server confirmation", async () => {
    const storage = createMemoryEncryptedStorage();
    const cipher = createPrefixCipher();
    const auditEvents: OfflineQueueAuditEvent[] = [];
    const transport: OfflineSubmissionTransportPort = {
      submitOfflineEnvelope: vi.fn(async (envelope) => ({
        status: 200,
        confirmation: {
          idempotencyKey: envelope.idempotencyKey,
          consentRevision: envelope.consentRevision,
          confirmedAt: "2026-12-01T10:05:00.000Z",
        },
      })),
    };

    const queue = createBeaconOfflineConsentQueue({
      participantKey: "PART-001",
      storage,
      cipher,
      transport,
      nowIso: () => "2026-12-01T10:01:00.000Z",
      onAuditEvent: (event) => auditEvents.push(event),
    });

    const command = makeCommand();
    await queue.enqueue(command);
    await queue.enqueue(command);

    const pendingBefore = await queue.pending();
    expect(pendingBefore).toHaveLength(1);

    // Raw storage must be encrypted (never contain clinical payload plaintext).
    const rawCiphertext =
      storage.dump().get("beacon.offline.queue.PART-001") ?? "";
    expect(rawCiphertext.startsWith("enc:v1:")).toBe(true);
    expect(rawCiphertext).not.toContain("PRO-DAILY-PAIN");

    const summary = await queue.replayPending();
    expect(summary.confirmedKeys).toEqual(["idem-001"]);
    expect(summary.deniedKeys).toEqual([]);
    expect(await queue.pending()).toHaveLength(0);
    expect(storage.dump().size).toBe(0);
    expect(auditEvents.map((e) => e.eventType)).toEqual([
      "enqueued",
      "replayed",
      "confirmed_and_wiped",
    ]);
  });

  it("handles withdrawn consent or lost eligibility denial (403/409) with metadata-only audit and zero payload leak", async () => {
    const storage = createMemoryEncryptedStorage();
    const cipher = createPrefixCipher();
    const auditEvents: OfflineQueueAuditEvent[] = [];
    const transport: OfflineSubmissionTransportPort = {
      submitOfflineEnvelope: vi.fn(async () => ({
        status: 403,
        reasonCode: "CONSENT_WITHDRAWN",
      })),
    };

    const queue = createBeaconOfflineConsentQueue({
      participantKey: "PART-002",
      storage,
      cipher,
      transport,
      nowIso: () => "2026-12-01T11:00:00.000Z",
      onAuditEvent: (event) => auditEvents.push(event),
    });

    await queue.enqueue(
      makeCommand({
        idempotencyKey: "idem-withdrawn-1",
        submission: { sensitiveNote: "PRIVATE_CLINICAL_TEXT" },
      })
    );

    const summary = await queue.replayPending();
    expect(summary.deniedKeys).toEqual(["idem-withdrawn-1"]);
    expect(summary.confirmedKeys).toEqual([]);
    expect(await queue.pending()).toHaveLength(0);

    const denialAudit = auditEvents.find(
      (e) => e.eventType === "denied_scope_or_consent"
    );
    expect(denialAudit).toBeDefined();
    expect(denialAudit?.statusCode).toBe(403);
    expect(denialAudit?.reasonCode).toBe("CONSENT_WITHDRAWN");
    expect(JSON.stringify(auditEvents)).not.toContain("PRIVATE_CLINICAL_TEXT");
  });

  it("replays to /api/v1/participant/offline-submissions with stable X-Idempotency-Key header", async () => {
    const fetchMock = vi.fn(
      async () =>
        new Response(
          JSON.stringify({
            idempotencyKey: "idem-http-1",
            consentRevision: "v2.0",
            confirmedAtUtc: "2026-12-01T12:00:00.000Z",
          }),
          { status: 200, headers: { "Content-Type": "application/json" } }
        )
    );

    const transport = createParticipantPortalOfflineTransport(
      fetchMock as unknown as typeof fetch,
      "https://portal.cadence.test",
      () => "participant-jwt-token"
    );

    const result = await transport.submitOfflineEnvelope({
      idempotencyKey: "idem-http-1",
      consentRevision: "v2.0",
      participantKey: "PART-003",
      capturedAtUtc: "2026-12-01T11:55:00.000Z",
      payloadHash: "fnv1a-00000001",
      locale: "es-ES",
    });

    expect(result.status).toBe(200);
    expect(result.confirmation?.idempotencyKey).toBe("idem-http-1");
    expect(fetchMock).toHaveBeenCalledWith(
      "https://portal.cadence.test/api/v1/participant/offline-submissions",
      expect.objectContaining({
        method: "POST",
        headers: expect.objectContaining({
          "X-Idempotency-Key": "idem-http-1",
          Authorization: "Bearer participant-jwt-token",
        }),
      })
    );
  });
});
