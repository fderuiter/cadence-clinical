<template>
  <div v-if="blockers.length > 0" class="lock-blocker-list-wrap">
    <ul :class="['lock-blocker-list', listClass]" :data-testid="listTestId">
      <li
        v-for="(blocker, idx) in blockers"
        :key="`${blocker.kind}-${blocker.target_ref ?? blocker.finding_ref ?? blocker.query_ref ?? idx}-${idx}`"
        class="lock-blocker-item"
        :data-blocker-kind="normalizeLockBlockerKind(blocker.kind)"
      >
        <span
          class="clinical-badge lock-blocker-kind-badge"
          :data-testid="
            badgeTestIdPrefix
              ? `${badgeTestIdPrefix}${normalizeLockBlockerKind(blocker.kind)}`
              : undefined
          "
        >
          {{
            formatLockBlockerKindLabel(
              blocker.kind,
              Boolean(blocker.signature_superseded)
            )
          }}
        </span>
        <template v-if="blocker.masked">
          <span class="lock-blocker-masked">
            Masked ({{ blocker.mask ?? "Restricted" }})
          </span>
          <strong
            v-if="formatMaskedBlockerOwner(blocker)"
            class="lock-blocker-owner"
          >
            {{ formatMaskedBlockerOwner(blocker) }}:
          </strong>
          <span v-if="blocker.next_action" class="lock-blocker-action">
            — {{ blocker.next_action }}
          </span>
        </template>
        <template v-else>
          <strong v-if="blocker.owner" class="lock-blocker-owner">
            {{ blocker.owner }}:
          </strong>
          <NodeRefChip
            v-for="chip in getBlockerChips(blocker)"
            :key="chip.key"
            :node-ref="chip.ref"
            :fallback-title="chip.fallback"
            :resolve-remotely="false"
            include-kind
          />
          <span
            v-if="formatLockBlockerDetail(blocker)"
            class="lock-blocker-detail"
          >
            {{ formatLockBlockerDetail(blocker) }}
          </span>
          <span v-if="blocker.next_action" class="lock-blocker-action">
            — {{ blocker.next_action }}
          </span>
        </template>
      </li>
    </ul>

    <div
      v-if="
        hasMore ||
        (typeof totalCount === 'number' && totalCount > blockers.length)
      "
      class="lock-blocker-pagination tabular-nums"
      :data-testid="
        listTestId ? `${listTestId}-pagination` : 'lock-blocker-pagination'
      "
    >
      <span class="lock-blocker-pagination-count">
        Showing {{ blockers.length }} of {{ totalCount ?? blockers.length }}
        blockers
      </span>
      <button
        v-if="hasMore"
        type="button"
        class="btn btn-secondary lock-blocker-load-more"
        :data-testid="loadMoreTestId"
        :disabled="loading"
        @click="emit('loadMore')"
      >
        {{ loading ? "Loading blockers…" : "Load more blockers" }}
      </button>
    </div>
  </div>
</template>

<script setup lang="ts">
import { watch } from "vue";
import type { KernelLockBlocker } from "../../api/kernelApi";
import { seedNodeSummary } from "../../canvas/nodeResolver";
import {
  formatLockBlockerDetail,
  formatLockBlockerFallbackTitle,
  formatLockBlockerKindLabel,
  formatMaskedBlockerOwner,
  normalizeLockBlockerKind,
} from "../../composables/useSignedKernelLock";
import NodeRefChip from "./NodeRefChip.vue";

const props = withDefaults(
  defineProps<{
    blockers: KernelLockBlocker[];
    totalCount?: number;
    loading?: boolean;
    hasMore?: boolean;
    listTestId?: string;
    listClass?: string;
    badgeTestIdPrefix?: string;
    loadMoreTestId?: string;
  }>(),
  {
    totalCount: undefined,
    loading: false,
    hasMore: false,
    listTestId: undefined,
    listClass: "",
    badgeTestIdPrefix: undefined,
    loadMoreTestId: undefined,
  }
);

const emit = defineEmits<{
  (e: "loadMore"): void;
}>();

function seedBlockerNodeSummaries(items: KernelLockBlocker[]): void {
  for (const blocker of items) {
    if (!blocker || blocker.masked) continue;
    if (blocker.target_ref) {
      const targetKind = (
        blocker.target_kind ||
        blocker.target_ref.split(":", 1)[0] ||
        ""
      )
        .trim()
        .toLowerCase();
      if (targetKind === "enrollment") {
        seedNodeSummary(blocker.target_ref, {
          kind: "enrollment",
          code: blocker.subject_code ?? null,
        });
      } else if (targetKind === "collection_instance") {
        seedNodeSummary(blocker.target_ref, {
          kind: "collection_instance",
          code: blocker.collection_spec_id ?? null,
          title:
            blocker.collection_title ??
            formatLockBlockerFallbackTitle(blocker) ??
            null,
        });
      } else if (targetKind === "observation") {
        seedNodeSummary(blocker.target_ref, {
          kind: "observation",
          code: blocker.item_id ?? null,
          title:
            blocker.item_label ??
            blocker.collection_title ??
            formatLockBlockerFallbackTitle(blocker) ??
            null,
        });
      } else {
        seedNodeSummary(blocker.target_ref, {
          code: blocker.subject_code ?? null,
          title: formatLockBlockerFallbackTitle(blocker) ?? null,
        });
      }
    }
    if (blocker.query_ref && blocker.query_ref !== blocker.target_ref) {
      seedNodeSummary(blocker.query_ref, {
        title: blocker.query_text ?? blocker.item_label ?? "Open query",
      });
    }
    if (blocker.finding_ref && blocker.finding_ref !== blocker.target_ref) {
      seedNodeSummary(blocker.finding_ref, {
        code: blocker.rule_id ?? null,
        title: blocker.item_label ?? blocker.collection_title ?? null,
      });
    }
  }
}

watch(
  () => props.blockers,
  (items) => {
    seedBlockerNodeSummaries(items);
  },
  { immediate: true }
);

function getBlockerChips(blocker: KernelLockBlocker) {
  const chips: Array<{ key: string; ref: string; fallback?: string }> = [];
  if (blocker.target_ref) {
    chips.push({
      key: `t-${blocker.target_ref}`,
      ref: blocker.target_ref,
      fallback: formatLockBlockerFallbackTitle(blocker),
    });
  }
  if (blocker.query_ref && blocker.query_ref !== blocker.target_ref) {
    chips.push({
      key: `q-${blocker.query_ref}`,
      ref: blocker.query_ref,
      fallback: blocker.query_text ?? undefined,
    });
  }
  if (blocker.finding_ref && blocker.finding_ref !== blocker.target_ref) {
    chips.push({
      key: `f-${blocker.finding_ref}`,
      ref: blocker.finding_ref,
      fallback: blocker.rule_id ?? undefined,
    });
  }
  return chips;
}
</script>

<style scoped>
.lock-blocker-list-wrap {
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
  max-width: 100%;
}

.lock-blocker-list {
  margin: 8px 0 0;
  padding-left: 18px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
  overflow-wrap: anywhere;
  font-size: 0.85rem;
  font-variant-numeric: tabular-nums;
}

.lock-blocker-item {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  min-width: 0;
  max-width: 100%;
  overflow-wrap: anywhere;
}

.lock-blocker-kind-badge {
  display: inline-flex;
  align-items: center;
  padding: 2px 7px;
  border-radius: 4px;
  border: 1px solid var(--semantic-color-border);
  background: var(--semantic-color-surface-header);
  color: var(--semantic-color-text-dark);
  font-size: 0.75rem;
  font-weight: 600;
}

.lock-blocker-masked {
  color: var(--semantic-color-text-muted);
  font-style: italic;
}

.lock-blocker-owner {
  color: var(--semantic-color-text-dark);
}

.lock-blocker-action {
  color: var(--semantic-color-text-body);
}

.lock-blocker-pagination {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px 12px;
  padding-top: 6px;
  border-top: 1px solid var(--semantic-color-border);
  font-size: 0.8125rem;
  color: var(--semantic-color-text-muted);
}

.lock-blocker-load-more {
  min-height: 36px;
}
</style>
