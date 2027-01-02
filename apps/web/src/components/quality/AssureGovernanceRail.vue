<script setup lang="ts">
import type {
  InspectionBinderSummary,
  LockReadinessSnapshot,
  StudyLockEnforcementResult,
} from "../../composables/useAssureQualityQueries";
import type { ReleaseDispositionSummary } from "../../composables/useAssureDispositionQueries";
import { formatUtcTimestamp } from "./assureQualityFormatting";

defineProps<{
  canEvaluateLockReadiness: boolean;
  canEnforceLock: boolean;
  canExportInspectionBinder: boolean;
  readiness: LockReadinessSnapshot | null;
  lockResult: StudyLockEnforcementResult | null;
  binderResult: InspectionBinderSummary | null;
  latestDisposition?: ReleaseDispositionSummary | null;
  evaluatingReadiness: boolean;
  lockingStudy: boolean;
  assemblingBinder: boolean;
}>();

const emit = defineEmits<{
  (e: "evaluate-readiness"): void;
  (e: "request-lock"): void;
  (e: "request-binder"): void;
}>();
</script>

<template>
  <aside class="assure-column" aria-label="Study governance actions">
    <section class="assure-card" aria-labelledby="assure-lock-heading">
      <div class="assure-card-header">
        <div>
          <h2 id="assure-lock-heading" class="assure-card-title">
            Study Database Lock
          </h2>
          <p class="assure-card-subtitle">
            ICH E6(R3) readiness gate &amp; 21 CFR Part 11 sign-off
          </p>
        </div>
        <span
          v-if="readiness"
          :class="
            readiness.is_lock_ready
              ? 'assure-badge assure-badge-success'
              : 'assure-badge assure-badge-warning'
          "
        >
          {{ readiness.is_lock_ready ? "Lock Ready" : "Blockers Active" }}
        </span>
      </div>

      <div class="assure-card-body">
        <div v-if="readiness">
          <div class="assure-readiness-score assure-tabular">
            {{ readiness.readiness_score_percent }}%
          </div>
          <p class="assure-card-subtitle assure-tabular">
            Evaluated {{ formatUtcTimestamp(readiness.evaluated_at_utc) }}
          </p>
          <ul
            v-if="readiness.blockers && readiness.blockers.length > 0"
            class="assure-blocker-list"
          >
            <li
              v-for="blocker in readiness.blockers"
              :key="blocker.blocker_code || blocker.description"
            >
              <strong>{{ blocker.blocker_code }}:</strong>
              {{ blocker.description }}
            </li>
          </ul>
          <p v-else class="assure-card-subtitle">
            Zero open blockers detected across quality checks.
          </p>
        </div>
        <p v-else class="assure-card-subtitle">
          Run a live lock readiness evaluation to compute blocker posture before
          signing database lock.
        </p>

        <div
          v-if="canEvaluateLockReadiness || canEnforceLock"
          class="assure-rail-actions"
        >
          <button
            v-if="canEvaluateLockReadiness"
            id="btn-evaluate-lock-readiness"
            type="button"
            class="assure-btn assure-btn-secondary"
            :disabled="evaluatingReadiness"
            @click="emit('evaluate-readiness')"
          >
            {{
              evaluatingReadiness ? "Evaluating..." : "Evaluate Lock Readiness"
            }}
          </button>
          <button
            v-if="canEnforceLock"
            id="btn-execute-database-lock"
            type="button"
            class="assure-btn assure-btn-primary"
            :disabled="lockingStudy"
            @click="emit('request-lock')"
          >
            {{ lockingStudy ? "Signing Lock..." : "Execute Database Lock" }}
          </button>
        </div>

        <dl v-if="lockResult" class="assure-meta-dl">
          <dt>Lock status</dt>
          <dd>{{ lockResult.is_locked ? "Locked" : "Pending" }}</dd>
          <dt>Locked at</dt>
          <dd class="assure-tabular">
            {{ formatUtcTimestamp(lockResult.locked_at_utc) }}
          </dd>
          <dt>Summary</dt>
          <dd>{{ lockResult.message || "—" }}</dd>
        </dl>
      </div>
    </section>

    <section class="assure-card" aria-labelledby="assure-binder-heading">
      <div class="assure-card-header">
        <div>
          <h2 id="assure-binder-heading" class="assure-card-title">
            Regulatory Inspection Binder
          </h2>
          <p class="assure-card-subtitle">
            Merkle-verified inspection package compiled on server
          </p>
        </div>
      </div>

      <div class="assure-card-body">
        <p class="assure-card-subtitle">
          Requires electronic signature step-up and governed reason for change.
        </p>

        <div v-if="canExportInspectionBinder" class="assure-rail-actions">
          <button
            id="btn-compile-inspection-binder"
            type="button"
            class="assure-btn assure-btn-primary"
            :disabled="assemblingBinder"
            @click="emit('request-binder')"
          >
            {{
              assemblingBinder ? "Compiling..." : "Compile Inspection Binder"
            }}
          </button>
        </div>

        <dl v-if="binderResult" class="assure-meta-dl">
          <dt>Binder code</dt>
          <dd class="assure-mono">{{ binderResult.binder_code || "—" }}</dd>
          <dt>Compiled at</dt>
          <dd class="assure-tabular">
            {{ formatUtcTimestamp(binderResult.assembled_at_utc) }}
          </dd>
          <dt>Merkle root</dt>
          <dd class="assure-mono">
            {{ binderResult.merkle_root_sha256 || "—" }}
          </dd>
        </dl>
      </div>
    </section>

    <section
      class="assure-card"
      aria-labelledby="assure-rail-disposition-heading"
    >
      <div class="assure-card-header">
        <div>
          <h2 id="assure-rail-disposition-heading" class="assure-card-title">
            Release Disposition
          </h2>
          <p class="assure-card-subtitle">
            Latest Part 11 signed release attestation
          </p>
        </div>
      </div>
      <div class="assure-card-body">
        <dl v-if="latestDisposition" class="assure-meta-dl">
          <dt>Revision</dt>
          <dd class="assure-mono">{{ latestDisposition.use_revision }}</dd>
          <dt>Status</dt>
          <dd>{{ latestDisposition.disposition_status }}</dd>
          <dt>Approver</dt>
          <dd>{{ latestDisposition.approver_display_name }}</dd>
          <dt>Decided</dt>
          <dd class="assure-tabular">
            {{ formatUtcTimestamp(latestDisposition.decided_at_utc) }}
          </dd>
        </dl>
        <p v-else class="assure-card-subtitle">
          No release disposition recorded yet for this study.
        </p>
      </div>
    </section>
  </aside>
</template>
