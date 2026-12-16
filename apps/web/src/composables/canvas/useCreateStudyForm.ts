import { computed, ref, watch, type ComputedRef, type Ref } from "vue";
import type { LocationQueryRaw, Router } from "vue-router";
import {
  describeKernelError,
  kernelApi,
  type KernelSiteSummary,
  type KernelStudySummary,
} from "../../api/kernelApi";
import { handoffFocus } from "ui";
import type { StudyQuery } from "./canvasQueryTypes";
import {
  nextStudyIdempotencyKey,
  syncAuthStoreAfterStudyCreate,
  upsertVisibleStudy,
  type StudyCreateAuthStore,
} from "./useStudyDirectoryHelpers";

const MAX_CREATE_IMPORT_BYTES = 10 * 1024 * 1024;

export interface UseCreateStudyFormOptions {
  router: Router;
  authStore: StudyCreateAuthStore;
  visibleStudies: Ref<KernelStudySummary[]>;
  defaultStarterSite: ComputedRef<KernelSiteSummary | null>;
  selectedSponsorChoice: Ref<string>;
  linkSandboxSiteOnCreate: Ref<boolean>;
  loadStudyDirectory: () => Promise<void>;
  studyLocation: (
    query?: StudyQuery,
    code?: string
  ) => { name: string; params: { studyCode: string }; query: LocationQueryRaw };
}

export function useCreateStudyForm(options: UseCreateStudyFormOptions) {
  const {
    router,
    authStore,
    visibleStudies,
    defaultStarterSite,
    selectedSponsorChoice,
    linkSandboxSiteOnCreate,
    loadStudyDirectory,
    studyLocation,
  } = options;

  const newStudyCode = ref("");
  const newStudyTitle = ref("");
  const newStudyPhase = ref("Phase 2");
  const newSponsorName = ref("");
  const newSponsorCode = ref("");
  const newStudyReason = ref("");
  const createStudyFileInputRef = ref<HTMLInputElement | null>(null);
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
    return selectedSponsorChoice.value === "__new__"
      ? Boolean(newSponsorName.value.trim())
      : Boolean(selectedSponsorChoice.value);
  });

  watch(
    [
      newStudyCode,
      newStudyTitle,
      newStudyPhase,
      selectedSponsorChoice,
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
    if (createStudyFileInputRef.value) createStudyFileInputRef.value.value = "";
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
    createStudyFileInputRef.value?.click();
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
    const isNew = selectedSponsorChoice.value === "__new__";
    const starterSite =
      linkSandboxSiteOnCreate.value && defaultStarterSite.value
        ? defaultStarterSite.value
        : null;
    const created = await kernelApi.createStudy({
      code,
      title: newStudyTitle.value.trim(),
      phase: newStudyPhase.value.trim(),
      sponsorRef: isNew ? null : selectedSponsorChoice.value,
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
    visibleStudies.value = upsertVisibleStudy(visibleStudies.value, created);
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
          studyLocation(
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
      await loadStudyDirectory();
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

  function setCreateStudyTextField(
    field:
      | "newStudyCode"
      | "newStudyTitle"
      | "newStudyPhase"
      | "selectedSponsorChoice"
      | "newSponsorName"
      | "newSponsorCode"
      | "newStudyReason",
    value: string
  ) {
    const map = {
      newStudyCode,
      newStudyTitle,
      newStudyPhase,
      selectedSponsorChoice,
      newSponsorName,
      newSponsorCode,
      newStudyReason,
    };
    map[field].value = value;
  }

  function setLinkSandboxSiteOnCreate(value: boolean) {
    linkSandboxSiteOnCreate.value = value;
  }

  function setCreateStudyFileInput(el: HTMLInputElement | null) {
    createStudyFileInputRef.value = el;
  }

  return {
    newStudyCode,
    newStudyTitle,
    newStudyPhase,
    newSponsorName,
    newSponsorCode,
    newStudyReason,
    createStudyFileInputRef,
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
    setCreateStudyTextField,
    setLinkSandboxSiteOnCreate,
    setCreateStudyFileInput,
  };
}
