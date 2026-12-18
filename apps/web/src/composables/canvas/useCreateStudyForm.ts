import { computed, ref, watch } from "vue";
import type { Router } from "vue-router";
import {
  describeKernelError,
  kernelApi,
  type KernelStudySummary,
} from "../../api/kernelApi";
import { handoffFocus } from "ui/composables";
import {
  nextStudyIdempotencyKey,
  syncAuthStoreAfterStudyCreate,
  upsertVisibleStudy,
  type StudyCreateAuthStore,
  type useStudyDirectory,
} from "./useStudyDirectory";

const MAX_CREATE_IMPORT_BYTES = 10 * 1024 * 1024;

export function useCreateStudyForm(
  directory: ReturnType<typeof useStudyDirectory>,
  router: Router,
  authStore: StudyCreateAuthStore
) {
  const newStudyCode = ref("");
  const newStudyTitle = ref("");
  const newStudyPhase = ref("Phase 2");
  const newSponsorName = ref("");
  const newSponsorCode = ref("");
  const newStudyReason = ref("");
  const fileInputRef = ref<HTMLInputElement | null>(null);
  const newStudyImportFile = ref<File | null>(null);
  const createIdempotencyKey = ref("");
  const createImportIdempotencyKey = ref("");
  const pendingCreatedStudy = ref<KernelStudySummary | null>(null);
  const creatingStudy = ref(false);
  const creatingStudyStep = ref<"study" | "import">("study");
  const createStudyError = ref("");
  const createStudySuccess = ref("");
  const lastCreatedStudyCode = ref("");

  const createStudyButtonLabel = computed(() => {
    if (creatingStudy.value) {
      return newStudyImportFile.value
        ? "Creating study & importing draft…"
        : "Creating study…";
    }
    return newStudyImportFile.value
      ? "Create study & import draft"
      : "Create study";
  });

  const canCreateStudy = computed(() => {
    if (creatingStudy.value) return false;
    if (!newStudyCode.value.trim() || !newStudyTitle.value.trim()) return false;
    if (!newStudyPhase.value.trim() || !newStudyReason.value.trim()) {
      return false;
    }
    return directory.selectedSponsorChoice.value === "__new__"
      ? Boolean(newSponsorName.value.trim())
      : Boolean(directory.selectedSponsorChoice.value);
  });

  watch(
    [
      newStudyCode,
      newStudyTitle,
      newStudyPhase,
      directory.selectedSponsorChoice,
      newSponsorName,
      newSponsorCode,
    ],
    () => {
      createIdempotencyKey.value = "";
      pendingCreatedStudy.value = null;
    }
  );

  watch(newStudyReason, () => {
    createIdempotencyKey.value = "";
    createImportIdempotencyKey.value = "";
  });

  function clearCreateStudyFile() {
    newStudyImportFile.value = null;
    createImportIdempotencyKey.value = "";
    if (fileInputRef.value) fileInputRef.value.value = "";
  }

  function resetCreateStudyForm() {
    newStudyCode.value = "";
    newStudyTitle.value = "";
    newSponsorName.value = "";
    newSponsorCode.value = "";
    newStudyReason.value = "";
    clearCreateStudyFile();
    createIdempotencyKey.value = "";
    pendingCreatedStudy.value = null;
  }

  function openCreateStudyFilePicker() {
    createStudyError.value = "";
    fileInputRef.value?.click();
  }

  function onClearCreateStudyFileClick() {
    clearCreateStudyFile();
    void handoffFocus("#create-study-choose-file");
  }

  function onCreateStudyFileSelected(event: Event) {
    const input = event.target as HTMLInputElement | null;
    const picked = input?.files?.[0] ?? null;
    createStudyError.value = "";
    createImportIdempotencyKey.value = "";
    if (!picked) {
      newStudyImportFile.value = null;
      return;
    }
    if (picked.size > MAX_CREATE_IMPORT_BYTES) {
      newStudyImportFile.value = null;
      if (input) input.value = "";
      createStudyError.value = `File '${picked.name}' exceeds the 10 MB synchronous upload limit.`;
      return;
    }
    newStudyImportFile.value = picked;
  }

  async function createOrReuseStudy(code: string): Promise<KernelStudySummary> {
    if (pendingCreatedStudy.value?.code.toUpperCase() === code.toUpperCase()) {
      return pendingCreatedStudy.value;
    }
    const isNew = directory.selectedSponsorChoice.value === "__new__";
    const starterSite =
      directory.linkSandboxSiteOnCreate.value &&
      directory.defaultStarterSite.value
        ? directory.defaultStarterSite.value
        : null;
    const created = await kernelApi.createStudy({
      code,
      title: newStudyTitle.value.trim(),
      phase: newStudyPhase.value.trim(),
      sponsorRef: isNew ? null : directory.selectedSponsorChoice.value,
      sponsorName: isNew ? newSponsorName.value.trim() : null,
      sponsorCode:
        isNew && newSponsorCode.value.trim()
          ? newSponsorCode.value.trim()
          : null,
      linkSandboxSite: Boolean(starterSite),
      initialSiteRef: starterSite?.ref ?? null,
      reason: newStudyReason.value.trim(),
      idempotencyKey: createIdempotencyKey.value,
    });
    pendingCreatedStudy.value = created;
    await syncAuthStoreAfterStudyCreate(authStore, created, starterSite);
    directory.visibleStudies.value = upsertVisibleStudy(
      directory.visibleStudies.value,
      created
    );
    return created;
  }

  async function submitCreateStudy() {
    if (typeof kernelApi.createStudy !== "function") return;
    createStudyError.value = "";
    createStudySuccess.value = "";
    createIdempotencyKey.value ||= nextStudyIdempotencyKey();
    creatingStudy.value = true;
    creatingStudyStep.value = "study";
    try {
      const created = await createOrReuseStudy(newStudyCode.value.trim());
      if (
        newStudyImportFile.value &&
        typeof kernelApi.importProtocolDraft === "function"
      ) {
        creatingStudyStep.value = "import";
        createImportIdempotencyKey.value ||= nextStudyIdempotencyKey();
        const imported = await kernelApi.importProtocolDraft({
          studyRef: created.ref || created.code,
          file: newStudyImportFile.value,
          reason: newStudyReason.value.trim(),
          idempotencyKey: createImportIdempotencyKey.value,
        });
        resetCreateStudyForm();
        await router.push(
          directory.studyLocation(
            {
              stage: "design",
              section: "protocol-versions",
              node: imported.version?.ref || undefined,
            },
            created.code
          )
        );
        return;
      }
      lastCreatedStudyCode.value = created.code;
      createStudySuccess.value = `Study ${created.code} (${created.title}) registered and ready in your visible study list.`;
      resetCreateStudyForm();
      await directory.loadStudyDirectory();
      void handoffFocus([
        "#btn-open-created-study",
        "#create-study-success",
        "#create-study-code",
      ]);
    } catch (err) {
      createStudyError.value = describeKernelError(err);
    } finally {
      creatingStudy.value = false;
      creatingStudyStep.value = "study";
    }
  }

  return {
    newStudyCode,
    newStudyTitle,
    newStudyPhase,
    newSponsorName,
    newSponsorCode,
    newStudyReason,
    fileInputRef,
    newStudyImportFile,
    creatingStudy,
    creatingStudyStep,
    createStudyError,
    createStudySuccess,
    lastCreatedStudyCode,
    createStudyButtonLabel,
    canCreateStudy,
    openCreateStudyFilePicker,
    onClearCreateStudyFileClick,
    onCreateStudyFileSelected,
    submitCreateStudy,
  };
}
