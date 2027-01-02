import { DEMO_TENANT_UUID } from "demo-fixtures";

export const MAX_VERIFY_ENTRIES = 10_000;
export const DEMO_HOST_KEY_ID = "kid-cadence-demo-2026-q4";

export const DEMO_HOST_PUBLIC_KEY_PEM = [
  "-----BEGIN PUBLIC KEY-----",
  "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAECadenceDemoHostCheckpointKey2026", // pragma: allowlist secret
  "-----END PUBLIC KEY-----",
].join("\n");

export const DEMO_CHECKPOINT = Object.freeze({
  checkpoint_id: "0195a8f0-7c21-7d3a-9e14-2b8c4d1f0a11", // deid-ignore
  tenant_id: DEMO_TENANT_UUID,
  chain_id: "kernel.audit.primary",
  entry_count: 14820, // deid-ignore
  final_digest:
    "a9f3c2d81e4b6079c3f14a5b2e8d9c0f7a1b3c5d7e9f1a2b3c4d5e6f7a8b81d4", // pragma: allowlist secret
  cutoff_at_utc: "2026-12-14T04:45:00Z",
  sealed_at_utc: "2026-12-14T04:45:12Z",
  sealed_by: "cadence-kernel-sealer@cadence.clinical",
  key_id: DEMO_HOST_KEY_ID,
  algorithm: "ECDSA-P256-SHA256",
  envelope_version: "v1",
  signature_base64:
    "MEUCIQDN3y7P8r2xQ4kL9mN5vW1cX6zB8hJ0fG3tR5uY2iO9wAIgK7pL2mN4vQ8rS6tU1wX3yZ5aB7cD9eF1gH3iJ5kL7mM=", // pragma: allowlist secret
});

export function createInitialLegalHolds() {
  return [
    {
      hold_id: "0195a8f1-1001-7a10-8001-000000000001", // deid-ignore
      tenant_id: DEMO_TENANT_UUID,
      scope: "Study",
      scope_key: "ONC-2026-041",
      status: "Active",
      reason: "FDA BIMO inspection hold",
      placed_by: "Dr. Elena Vance",
      placed_at_utc: "2026-11-02T14:20:00Z",
      released_by: null,
      released_at_utc: null,
      release_reason: null,
    },
    {
      hold_id: "0195a8f1-1002-7a10-8002-000000000002", // deid-ignore
      tenant_id: DEMO_TENANT_UUID,
      scope: "RecordClass",
      scope_key: "eCRF-Audit",
      status: "Active",
      reason: "Litigation preservation notice",
      placed_by: "Marcus Chen, JD",
      placed_at_utc: "2026-10-18T09:15:00Z",
      released_by: null,
      released_at_utc: null,
      release_reason: null,
    },
    {
      hold_id: "0195a8f1-1003-7a10-8003-000000000003", // deid-ignore
      tenant_id: DEMO_TENANT_UUID,
      scope: "Study",
      scope_key: "CARD-2025-019",
      status: "Released",
      reason: "Archival retention review complete",
      placed_by: "Sarah Jenkins",
      placed_at_utc: "2026-08-04T16:40:00Z",
      released_by: "Dr. Elena Vance",
      released_at_utc: "2026-10-01T11:30:00Z",
      release_reason: "Retention review sign-off archived",
    },
  ];
}

export function createInitialDispositionDecisions() {
  return [
    {
      decision_id: "0195a8f2-2001-7b20-8001-000000000001", // deid-ignore
      tenant_id: DEMO_TENANT_UUID,
      scope: "Study",
      scope_key: "ONC-2026-041",
      record_class: "eCRF-Audit",
      operation: "Purge Expired",
      decision: "Blocked — Active Legal Hold",
      reason: "FDA BIMO inspection hold",
      actor_id: "System Retention Job",
      decided_at_utc: "2026-12-14T02:00:00Z",
      hold_summary_json: JSON.stringify([
        {
          hold_id: "0195a8f1-1001-7a10-8001-000000000001",
          scope: "Study",
          scope_key: "ONC-2026-041",
          status: "Active",
          reason: "FDA BIMO inspection hold",
          placed_by: "Dr. Elena Vance",
          placed_at_utc: "2026-11-02T14:20:00Z",
        },
      ]),
    },
    {
      decision_id: "0195a8f2-2002-7b20-8002-000000000002", // deid-ignore
      tenant_id: DEMO_TENANT_UUID,
      scope: "RecordClass",
      scope_key: "eCRF-Audit",
      operation: "Archive & Delete",
      decision: "Blocked — Active Legal Hold",
      reason: "Litigation preservation notice",
      actor_id: "System Retention Job",
      decided_at_utc: "2026-12-13T23:30:00Z",
      hold_summary_json: JSON.stringify([
        {
          hold_id: "0195a8f1-1002-7a10-8002-000000000002",
          scope: "RecordClass",
          scope_key: "eCRF-Audit",
          status: "Active",
          reason: "Litigation preservation notice",
          placed_by: "Marcus Chen, JD",
          placed_at_utc: "2026-10-18T09:15:00Z",
        },
      ]),
    },
  ];
}
