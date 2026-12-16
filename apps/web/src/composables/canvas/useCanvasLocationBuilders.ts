import { computed, type Ref } from "vue";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import {
  collectionInstanceRef,
  observationNodeRef,
} from "../../canvas/nodeRef";
import { promoteParticipantInspectorNode } from "../../canvas/palette";
import { participantNodeRef } from "../../stores/studyCanvas";
import { formatFormLabel, type StudyQuery } from "./canvasQueryTypes";
import {
  buildEcrfHandoffLocation,
  buildStudyLocation,
  resolveSiteForFormLink,
} from "./canvasLocationHelpers";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";

export interface UseCanvasLocationBuildersOptions {
  state: CanvasRouteState;
  canvas: StudyCanvasStore;
  loadedForm: Ref<EcrfForm | null>;
}

export function useCanvasLocationBuilders(
  options: UseCanvasLocationBuildersOptions
) {
  const { state, canvas, loadedForm } = options;

  function studyLocation(query: StudyQuery = {}, code = state.studyCode.value) {
    return buildStudyLocation(query, code);
  }

  function scopedStudyLocation(
    query: StudyQuery = {},
    code = state.studyCode.value
  ) {
    const preservedNode =
      state.activeInspectorParticipantNodeParam.value || undefined;
    const promoted = promoteParticipantInspectorNode(preservedNode, query.node);
    return studyLocation(
      {
        site: state.siteFilter.value || state.zoomSite.value || undefined,
        participant:
          state.activeParticipantScopeParam.value || promoted || undefined,
        version: state.versionScopeText.value || undefined,
        node: promoted ? undefined : preservedNode,
        ...query,
      },
      code
    );
  }

  function recordLocationFor(participant: SubjectSummary) {
    return studyLocation({
      stage: "conduct",
      participant: participantNodeRef(participant),
    });
  }

  function newFormLocationFor(participant: SubjectSummary) {
    return studyLocation({
      stage: "conduct",
      participant: participantNodeRef(participant),
      form: "new",
    });
  }

  function newFormCellLocationFor(
    participant: SubjectSummary,
    specId: string,
    visitId?: string | null
  ) {
    return studyLocation({
      stage: "conduct",
      participant: participantNodeRef(participant),
      form: "new",
      spec: specId || undefined,
      visit: visitId || undefined,
    });
  }

  function ecrfHandoffLocationFor(participant: SubjectSummary) {
    return buildEcrfHandoffLocation(
      participant,
      state,
      canvas,
      loadedForm.value
    );
  }

  function dataEntryLocationFor(participant: SubjectSummary) {
    return newFormLocationFor(participant);
  }

  function formLocationById(formId: string, itemId?: string | null) {
    const preserveData = state.isDataWorklistSection.value;
    return studyLocation({
      stage: preserveData ? "data" : "conduct",
      section: preserveData ? state.section.value!.id : undefined,
      site: resolveSiteForFormLink(state),
      participant: state.activeParticipantNodeText.value || undefined,
      form: collectionInstanceRef(formId) ?? undefined,
      item: itemId || undefined,
    });
  }

  function observationLocationFromRecord(
    observationId: string,
    formId?: string,
    itemId?: string | null
  ) {
    return studyLocation({
      stage: "conduct",
      site: state.siteFilter.value || undefined,
      participant: state.activeParticipantNodeText.value || undefined,
      form: formId ? (collectionInstanceRef(formId) ?? undefined) : undefined,
      item: itemId || undefined,
      observation: observationNodeRef(observationId) ?? undefined,
    });
  }

  function observationLocationFromForm(
    observationId: string,
    formId: string,
    itemId?: string | null
  ) {
    const preserveData = state.isDataWorklistSection.value;
    const formRef = collectionInstanceRef(
      formId || state.openFormId.value || ""
    );
    return studyLocation({
      stage: preserveData ? "data" : "conduct",
      section: preserveData ? state.section.value!.id : undefined,
      site: resolveSiteForFormLink(state),
      participant: state.activeParticipantNodeText.value || undefined,
      form: formRef ?? undefined,
      item: itemId || state.highlightItemQuery.value || undefined,
      observation: observationNodeRef(observationId) ?? undefined,
    });
  }

  const zoomParticipantLocation = computed(() => {
    if (state.zoomParticipant.value) {
      const base = recordLocationFor(state.zoomParticipant.value);
      return state.siteFilter.value
        ? studyLocation({
            stage: "conduct",
            site: state.siteFilter.value,
            participant: base.query.participant as string | undefined,
          })
        : base;
    }
    if (state.participantCodeQuery.value) {
      return studyLocation({
        stage: "conduct",
        site: state.zoomSite.value || undefined,
        participant: state.participantCodeQuery.value,
      });
    }
    return studyLocation({
      stage: "conduct",
      section: "participants",
      site: state.zoomSite.value || undefined,
    });
  });

  const zoomFormLocation = computed(() =>
    state.openFormId.value
      ? formLocationById(
          state.openFormId.value,
          state.highlightItemQuery.value || undefined
        )
      : studyLocation({
          stage: "conduct",
          participant: state.activeParticipantNodeText.value || undefined,
          form: "new",
        })
  );

  const formBackLocation = computed(() => {
    if (state.isDataWorklistSection.value) {
      return studyLocation({
        stage: "data",
        section: state.section.value!.id,
        site: state.siteFilter.value || undefined,
      });
    }
    return state.activeFormParticipant.value
      ? recordLocationFor(state.activeFormParticipant.value)
      : studyLocation({
          stage: "conduct",
          section: "participants",
          site: state.zoomSite.value || undefined,
        });
  });

  const formBackLabel = computed(() => {
    if (state.isDataWorklistSection.value) {
      return `Back to ${state.section.value!.label}`;
    }
    if (state.activeFormParticipant.value) {
      return `Back to ${state.activeFormParticipant.value.subject_id}`;
    }
    return state.zoomSite.value
      ? `Back to Site ${state.zoomSite.value} participants`
      : `Back to ${state.studyCode.value} participants`;
  });

  const observationReturnLocation = computed(() => {
    if (state.openFormId.value) {
      return formLocationById(
        state.openFormId.value,
        state.highlightItemQuery.value || undefined
      );
    }
    if (state.isDataWorklistSection.value) {
      return studyLocation({
        stage: "data",
        section: state.section.value!.id,
        site: state.siteFilter.value || undefined,
      });
    }
    if (state.activeFormParticipant.value) {
      const base = recordLocationFor(state.activeFormParticipant.value);
      return state.siteFilter.value
        ? studyLocation({
            stage: "conduct",
            site: state.siteFilter.value,
            participant: base.query.participant as string | undefined,
          })
        : base;
    }
    return state.zoomSite.value
      ? studyLocation({
          stage: "conduct",
          section: "participants",
          site: state.zoomSite.value,
        })
      : studyLocation();
  });

  const observationReturnLabel = computed(() => {
    if (state.openFormId.value) {
      const form = loadedForm.value;
      return form && form.form_id === state.openFormId.value
        ? `Back to ${formatFormLabel(form)}`
        : "Back to form";
    }
    if (state.isDataWorklistSection.value) {
      return `Back to ${state.section.value!.label}`;
    }
    if (state.activeFormParticipant.value) {
      return `Back to ${state.activeFormParticipant.value.subject_id}`;
    }
    return state.zoomSite.value
      ? `Back to Site ${state.zoomSite.value} participants`
      : `Back to ${state.studyCode.value} home`;
  });

  return {
    studyLocation,
    scopedStudyLocation,
    recordLocationFor,
    newFormLocationFor,
    newFormCellLocationFor,
    ecrfHandoffLocationFor,
    dataEntryLocationFor,
    formLocationById,
    observationLocationFromRecord,
    observationLocationFromForm,
    zoomParticipantLocation,
    zoomFormLocation,
    formBackLocation,
    formBackLabel,
    observationReturnLocation,
    observationReturnLabel,
  };
}
