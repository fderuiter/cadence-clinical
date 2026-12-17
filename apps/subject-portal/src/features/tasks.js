// 1. My Tasks: the assigned questionnaires list, its loading and retry.
import { AlertTriangle, CheckCircle2 } from "lucide-vue-next";
import {
  createSrOnlyActionButton,
  handoffFocus,
  renderClinicalIconSvg,
} from "ui";
import {
  fetchAssignedInstruments,
  fetchAssignments,
  isAuthenticatedSession,
} from "../api/client.js";
import { registerVaultUnlockHook } from "../infrastructure/session-security.js";
import { state } from "../stores/state.js";
import {
  getAssignmentsFromDB,
  getDraftAssignmentIds,
  getInstrumentsFromDB,
  saveAssignmentsToDB,
  saveInstrumentsToDB,
} from "../sync-queue.js";
import { demoNowMs, isDemoModeActive } from "../utils/demoMode.js";
import { showToast } from "../widgets/toast.js";
import { login } from "./auth.js";
import { startQuestionnaire } from "./questionnaire.js";

const RECONSENT_TASK_GATE_MESSAGE =
  "Action required: Please review and sign your updated study consent form before starting or resuming surveys.";

// 1. My Tasks (Assigned Surveys)
export function renderTasks() {
  const loadingEl = document.getElementById("tasks-loading");
  const failureEl = document.getElementById("tasks-failure");
  const container = document.getElementById("tasks-list-container");
  const errorMsgEl = document.getElementById("tasks-error-msg");

  if (loadingEl) loadingEl.style.display = "none";
  if (failureEl) failureEl.style.display = "none";
  if (!container) return;
  container.style.display = "none";

  if (state.tasksLoading) {
    if (loadingEl) loadingEl.style.display = "block";
    return;
  }

  if (state.tasksError || state.assignmentsError) {
    if (failureEl) {
      failureEl.style.display = "block";
      if (errorMsgEl)
        errorMsgEl.textContent =
          state.tasksError ||
          "We are unable to connect to the study servers right now.";
    }
    // Populate container with error content so tests can inspect innerHTML,
    // but keep it visually hidden behind the failure overlay.
    if (container) {
      container.style.display = "none";
      container.innerHTML = `
        <div class="card" style="text-align: center; padding: 32px; color: var(--danger);">
          <p style="font-size: 18px; font-weight: 700; margin-bottom: 6px; display: inline-flex; align-items: center; gap: 8px;">${renderClinicalIconSvg(AlertTriangle, { size: 20 })}<span>Error loading tasks</span></p>
          <p style="font-size: 14px;">We are unable to connect to the study servers right now. Please check your connection and try again.</p>
        </div>
      `;
    }
    return;
  }

  if (container) {
    container.style.display = "block";
  }

  if (
    !isAuthenticatedSession() &&
    !isDemoModeActive() &&
    !state.session.userId &&
    state.assignments.length === 0
  ) {
    container.innerHTML = `
      <div id="tasks-signin-prompt" class="card" style="text-align: center; padding: 32px;">
        <p style="font-size: 18px; font-weight: 700; margin-bottom: 8px;">Sign in to access your study tasks</p>
        <p style="font-size: 14px; color: var(--text-muted); margin-bottom: 16px;">Authenticate with your participant credentials to view assigned questionnaires and sync clinical entries.</p>
        <button id="btn-tasks-login" type="button" class="btn btn-primary">Sign In</button>
      </div>
    `;
    const btnLogin = container.querySelector("#btn-tasks-login");
    if (btnLogin) {
      btnLogin.addEventListener("click", () => {
        login();
      });
    }
    return;
  }

  // To support both authenticated and unauthenticated mappings cleanly:
  const activeTasks = state.assignments.filter((task) => {
    const isCompleted = task.status === "COMPLETED" || task.version_index > 1;
    return !isCompleted;
  });

  if (activeTasks.length === 0) {
    container.innerHTML = `
      <div class="card" style="text-align: center; padding: 32px; color: var(--text-muted);">
        <p style="font-size: 18px; font-weight: 700; margin-bottom: 6px; display: inline-flex; align-items: center; gap: 8px;">${renderClinicalIconSvg(CheckCircle2, { size: 20 })}<span>All caught up!</span></p>
        <p style="font-size: 14px;">You have no pending clinical questionnaires due today.</p>
      </div>
    `;
    return;
  }

  container.innerHTML = activeTasks
    .map((task) => {
      const instName =
        (state.instruments && state.instruments[task.instrument_id]?.name) ||
        task.instrument_name ||
        "Assigned Instrument";
      const isCompleted = task.status === "COMPLETED" || task.version_index > 1;
      const isPendingSync = task.status === "PENDING_SYNC";
      const hasDraft =
        !isCompleted &&
        !isPendingSync &&
        Boolean(task.has_draft || state.draftPresence?.[task.id]);
      const isOverdue =
        !isCompleted &&
        !isPendingSync &&
        (task.status === "OVERDUE" ||
          (task.due_at && new Date(task.due_at) < new Date(demoNowMs(0))));
      const statusClass = isPendingSync
        ? "pending"
        : isOverdue
          ? "overdue"
          : hasDraft
            ? "in-progress"
            : "pending";
      const statusLabel = isPendingSync
        ? "Pending Sync"
        : isOverdue
          ? hasDraft
            ? "Overdue · Draft Saved"
            : "Overdue"
          : hasDraft
            ? "Draft Saved"
            : "Pending";
      const dueText = task.due_at
        ? new Date(task.due_at).toLocaleString()
        : "—";
      const isTaskLoading = state.loadingTaskId === task.id;
      const isAnyTaskLoading = Boolean(state.loadingTaskId);
      const isReconsentBlocked = Boolean(state.pendingReconsent);
      const ctaLabel = isTaskLoading
        ? "Loading Survey..."
        : isReconsentBlocked
          ? "Re-Consent Required"
          : hasDraft
            ? "Resume Survey"
            : "Start Survey";
      const ctaClasses = hasDraft
        ? "btn btn-primary btn-start-task btn-resume-task"
        : "btn btn-primary btn-start-task";
      const actionHtml = isPendingSync
        ? `<span class="task-queued-note" style="font-size: 13px; color: var(--text-muted);">Awaiting server confirmation</span>`
        : createSrOnlyActionButton({
            label: ctaLabel,
            srContext: instName,
            className: ctaClasses,
            dataId: task.id,
            disabled: isAnyTaskLoading || isReconsentBlocked,
            ariaBusy: isTaskLoading,
          });

      return `
        <div class="task-item" id="task-card-${task.id}">
          <div class="task-meta">
            <span class="task-name">${instName}</span>
            <span class="task-due">Scheduled Due: <strong>${dueText}</strong></span>
          </div>
          <div style="display: flex; align-items: center; gap: 16px;">
            <span class="status-pill ${statusClass}">${statusLabel}</span>
            ${actionHtml}
          </div>
        </div>
      `;
    })
    .join("");

  // Attach events with duplicate-click busy guard during instrument fetch
  container.querySelectorAll(".btn-start-task").forEach((btn) => {
    btn.addEventListener("click", async () => {
      if (state.pendingReconsent) {
        state.taskActionError = RECONSENT_TASK_GATE_MESSAGE;
        showToast(RECONSENT_TASK_GATE_MESSAGE, { variant: "error" });
        renderTasks();
        return;
      }
      if (state.loadingTaskId || btn.disabled) return;
      const taskId = btn.getAttribute("data-id");
      if (!taskId) return;

      const srSpan = btn.querySelector(".sr-only");
      const originalNodes = Array.from(btn.childNodes).map((node) =>
        node.cloneNode(true)
      );
      state.loadingTaskId = taskId;
      btn.disabled = true;
      btn.setAttribute("aria-busy", "true");
      btn.textContent = "Loading Survey...";
      if (srSpan) {
        btn.appendChild(srSpan);
      }
      container.querySelectorAll(".btn-start-task").forEach((otherBtn) => {
        otherBtn.disabled = true;
      });

      try {
        await startQuestionnaire(taskId);
      } finally {
        state.loadingTaskId = null;
        if (btn.isConnected) {
          btn.disabled = false;
          btn.removeAttribute("aria-busy");
          btn.replaceChildren(...originalNodes);
        }
        if (state.currentView === "view-tasks") {
          renderTasks();
        }
      }
    });
  });
}

// Hydrates saved draft markers from IndexedDB so tasks show "Resume Survey" across reloads.
export async function hydrateDraftPresence(userId) {
  const ids = await getDraftAssignmentIds(userId);
  const nextPresence = {};
  for (const id of ids) {
    nextPresence[id] = true;
  }
  for (const assign of state.assignments || []) {
    if (assign?.has_draft) {
      nextPresence[assign.id] = true;
    } else if (nextPresence[assign?.id]) {
      assign.has_draft = true;
    }
  }
  state.draftPresence = nextPresence;
}

// Loads the participant's assignments, falling back to the IndexedDB cache.
export async function loadAssignedTasks(userId) {
  // Fetch Assignments/Tasks
  state.tasksLoading = true;
  state.tasksError = null;
  try {
    state.assignments = await fetchAssignments(userId);
    state.assignmentsError = false;
    try {
      await saveAssignmentsToDB(state.assignments);
    } catch (dbErr) {
      console.warn("Could not cache assignments to IndexedDB:", dbErr);
    }
  } catch (err) {
    state.tasksError = err.message || err;
    state.assignments = [];
    state.assignmentsError = true;
    try {
      const cachedAssignments = await getAssignmentsFromDB();
      if (cachedAssignments && cachedAssignments.length > 0) {
        state.assignments = cachedAssignments;
        state.tasksError = null;
        state.assignmentsError = false;
      }
    } catch (dbErr) {
      console.warn("Could not read assignments from IndexedDB:", dbErr);
    }
  } finally {
    state.tasksLoading = false;
  }
}

// Loads the assigned instrument definitions, falling back to the cache.
export async function loadAssignedInstruments(userId) {
  // Fetch Assigned Instruments
  state.instrumentsLoading = true;
  state.instrumentsError = null;
  try {
    const insts = await fetchAssignedInstruments(userId);
    state.instruments = {};
    insts.forEach((inst) => {
      state.instruments[inst.id] = inst;
    });
    try {
      await saveInstrumentsToDB(insts);
    } catch (dbErr) {
      console.warn("Could not cache instruments to IndexedDB:", dbErr);
    }
  } catch (err) {
    state.instrumentsError = err.message || err;
    state.instruments = {};
    try {
      const cachedInstruments = await getInstrumentsFromDB();
      if (cachedInstruments && cachedInstruments.length > 0) {
        cachedInstruments.forEach((inst) => {
          state.instruments[inst.id] = inst;
        });
        state.instrumentsError = null;
      }
    } catch (dbErr) {
      console.warn("Could not read instruments from IndexedDB:", dbErr);
    }
  } finally {
    state.instrumentsLoading = false;
  }
}

// Retry button on the task list failure state.
export async function retryTasks() {
  const startedInFailure =
    typeof document !== "undefined" &&
    Boolean(
      document.getElementById("tasks-failure")?.contains(document.activeElement)
    );
  state.tasksLoading = true;
  state.tasksError = null;
  state.assignmentsError = false;
  renderTasks();
  try {
    state.assignments = await fetchAssignments(state.session.userId);
    state.assignmentsError = false;
    try {
      await saveAssignmentsToDB(state.assignments);
    } catch (dbErr) {
      console.warn("Could not cache assignments to IndexedDB:", dbErr);
    }
    if (isAuthenticatedSession()) {
      try {
        const insts = await fetchAssignedInstruments(state.session.userId);
        state.instruments = {};
        insts.forEach((inst) => {
          state.instruments[inst.id] = inst;
        });
        try {
          await saveInstrumentsToDB(insts);
        } catch (dbErr) {
          console.warn("Could not cache instruments to IndexedDB:", dbErr);
        }
      } catch (e) {
        console.warn("Could not refetch instruments during retry:", e);
      }
    }
  } catch (err) {
    state.tasksError = err.message || err;
    state.assignmentsError = true;
    state.assignments = [];
    try {
      const cachedAssignments = await getAssignmentsFromDB();
      if (cachedAssignments && cachedAssignments.length > 0) {
        state.assignments = cachedAssignments;
        state.tasksError = null;
        state.assignmentsError = false;
      }
    } catch (dbErr) {
      console.warn("Could not read assignments from IndexedDB:", dbErr);
    }
    try {
      const cachedInstruments = await getInstrumentsFromDB();
      if (cachedInstruments && cachedInstruments.length > 0) {
        cachedInstruments.forEach((inst) => {
          state.instruments[inst.id] = inst;
        });
      }
    } catch (dbErr) {
      console.warn("Could not read instruments from IndexedDB:", dbErr);
    }
  } finally {
    state.tasksLoading = false;
    renderTasks();
    if (startedInFailure) {
      if (state.tasksError || state.assignmentsError) {
        void handoffFocus([
          "#btn-retry-tasks",
          "#tasks-view-heading",
          "#main-content",
        ]);
      } else {
        void handoffFocus([
          () =>
            document.querySelector(
              "#tasks-list-container button:not([disabled]), #tasks-list-container a[href], #tasks-list-container input:not([disabled])"
            ),
          "#tasks-view-heading",
          "#main-content",
        ]);
      }
    }
  }
}

registerVaultUnlockHook(async () => {
  await hydrateDraftPresence(state.session.userId);
  renderTasks();
});
