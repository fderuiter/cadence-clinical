<template>
  <div class="comprehension-quiz-builder-container card">
    <!-- Header with Mode Switcher & Threshold Control -->
    <div class="quiz-header">
      <div class="header-titles">
        <h2>Comprehension Check & Quiz Assessment</h2>
        <p class="subtitle">
          Draft questions and verify participant understanding before signature
          execution.
        </p>
      </div>

      <div class="header-actions">
        <!-- Mode Tabs -->
        <div class="mode-tabs" role="tablist">
          <button
            type="button"
            role="tab"
            :aria-selected="activeMode === 'authoring'"
            :class="['mode-tab-btn', { active: activeMode === 'authoring' }]"
            @click="setMode('authoring')"
          >
            Authoring Mode
          </button>
          <button
            type="button"
            role="tab"
            :aria-selected="activeMode === 'interactive'"
            :class="['mode-tab-btn', { active: activeMode === 'interactive' }]"
            @click="setMode('interactive')"
          >
            Interactive Assessment
          </button>
        </div>

        <div class="threshold-control">
          <label for="threshold-select">Passing Score Threshold:</label>
          <div class="threshold-input-wrapper">
            <input
              id="threshold-select"
              v-model.number="econsentStore.passingThreshold"
              type="number"
              min="0"
              max="100"
              step="5"
              class="form-control threshold-input"
            />
            <span class="percentage-symbol">%</span>
          </div>
        </div>
      </div>
    </div>

    <!-- ==================== AUTHORING MODE ==================== -->
    <div v-if="activeMode === 'authoring'" class="authoring-view">
      <div class="questions-list">
        <div
          v-if="econsentStore.quizQuestions.length === 0"
          class="no-questions"
        >
          <p>
            No comprehension check questions added yet. Click "Add Quiz
            Question" below to draft one.
          </p>
        </div>

        <div
          v-for="(q, qIndex) in econsentStore.quizQuestions"
          :key="q.id"
          class="question-item card"
        >
          <div class="question-item-header">
            <h3>Question #{{ qIndex + 1 }}</h3>
            <button
              type="button"
              class="btn-delete"
              title="Remove Question"
              @click="removeQuestion(qIndex)"
            >
              ✕ Remove
            </button>
          </div>

          <div class="form-group">
            <label :for="'q-text-' + q.id">Question Text:</label>
            <input
              :id="'q-text-' + q.id"
              v-model="q.text"
              type="text"
              placeholder="e.g. What is the main benefit of participating?"
              class="form-control"
              @input="updateTranslation(q)"
            />
          </div>

          <!-- Choices/Options Builder -->
          <div class="options-builder">
            <!-- eslint-disable-next-line vuejs-accessibility/label-has-for -->
            <label
              >Answer Choices (Select the radio button for the correct
              choice):</label
            >
            <div
              v-for="(opt, optIndex) in q.options"
              :key="optIndex"
              class="option-row"
            >
              <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
              <input
                type="radio"
                :name="'correct-opt-' + q.id"
                :checked="q.correctAnswerIndex === optIndex"
                title="Mark as correct answer"
                @change="q.correctAnswerIndex = optIndex"
              />
              <!-- eslint-disable-next-line vuejs-accessibility/form-control-has-label -->
              <input
                v-model="q.options[optIndex]"
                type="text"
                :placeholder="'Option ' + (optIndex + 1)"
                class="form-control option-input"
                @input="updateTranslation(q)"
              />
              <ClinicalIconButton
                class="btn-remove-opt"
                :disabled="q.options.length <= 2"
                title="Remove Option"
                :label="`Remove option ${optIndex + 1} for question ${qIndex + 1}`"
                @click="removeOption(qIndex, optIndex)"
              >
                ✕
              </ClinicalIconButton>
            </div>

            <button
              type="button"
              class="btn btn-secondary btn-small"
              @click="addOption(qIndex)"
            >
              Add Option Choice
            </button>
          </div>

          <div class="form-group hint-group">
            <label :for="'q-hint-' + q.id">Explanatory Feedback Hint:</label>
            <input
              :id="'q-hint-' + q.id"
              v-model="q.hint"
              type="text"
              placeholder="e.g. Hint: Refer to Section 2 of the consent document."
              class="form-control"
              @input="updateTranslation(q)"
            />
          </div>
        </div>
      </div>

      <div class="authoring-actions">
        <button
          type="button"
          class="btn btn-primary btn-add-question"
          @click="addQuestion"
        >
          Add Quiz Question
        </button>
        <button
          type="button"
          class="btn btn-secondary btn-import-template"
          @click="openTemplateDrawer"
        >
          Import from Template Library
        </button>
      </div>

      <QuizTemplateDrawer
        :is-open="isDrawerOpen"
        @close="closeTemplateDrawer"
        @import="handleImportTemplates"
      />
    </div>

    <!-- ==================== INTERACTIVE ASSESSMENT MODE ==================== -->
    <div v-else class="interactive-view">
      <div class="assessment-instructions">
        <p>
          Answer the questions below to verify your comprehension of the
          clinical consent document. Instant feedback will be provided upon
          checking your answers.
        </p>
      </div>

      <!-- Assessment Status / Score Banner -->
      <div
        :id="
          assessmentSubmitted && evaluationResult.passed
            ? 'assessment-result-banner'
            : undefined
        "
        :class="
          assessmentSubmitted && evaluationResult.passed
            ? ['assessment-result-card', 'passed']
            : 'sr-only'
        "
        role="status"
        aria-live="polite"
        aria-atomic="true"
      >
        <template v-if="assessmentSubmitted && evaluationResult.passed">
          <div class="result-icon">Item</div>
          <div class="result-details">
            <h3 class="result-title">Passing Threshold Met!</h3>
            <p class="result-score">
              Score: <strong>{{ evaluationResult.score }}%</strong> ({{
                evaluationResult.correctCount
              }}/{{ evaluationResult.total }} correct). Required passing
              threshold: <strong>{{ econsentStore.passingThreshold }}%</strong>.
            </p>
            <p class="result-message">
              Congratulations! You have satisfied the comprehension requirements
              and may proceed to dual-credential signature capture.
            </p>
          </div>
        </template>
      </div>
      <div
        :id="
          assessmentSubmitted && !evaluationResult.passed
            ? 'assessment-result-banner'
            : undefined
        "
        :class="
          assessmentSubmitted && !evaluationResult.passed
            ? ['assessment-result-card', 'failed']
            : 'sr-only'
        "
        role="alert"
        aria-live="assertive"
        aria-atomic="true"
      >
        <template v-if="assessmentSubmitted && !evaluationResult.passed">
          <div class="result-icon">Warning</div>
          <div class="result-details">
            <h3 class="result-title">Passing Threshold Not Met</h3>
            <p class="result-score">
              Score: <strong>{{ evaluationResult.score }}%</strong> ({{
                evaluationResult.correctCount
              }}/{{ evaluationResult.total }} correct). Required passing
              threshold: <strong>{{ econsentStore.passingThreshold }}%</strong>.
            </p>
            <p class="result-message">
              Please review the highlighted hints below and retry the
              comprehension assessment.
            </p>
          </div>
        </template>
      </div>

      <!-- Interactive Questions List -->
      <div class="assessment-questions-list">
        <div
          v-for="(q, qIndex) in econsentStore.quizQuestions"
          :key="q.id"
          class="assessment-question-card card"
        >
          <fieldset class="question-fieldset">
            <legend class="question-legend">
              <span class="q-number">Question #{{ qIndex + 1 }}:</span>
              <span class="q-text">{{ q.text }}</span>
            </legend>

            <div class="assessment-options-list" role="radiogroup">
              <label
                v-for="(opt, optIndex) in q.options"
                :key="optIndex"
                :class="[
                  'assessment-option-label',
                  {
                    selected: selectedAnswers[q.id] === optIndex,
                    correct:
                      assessmentSubmitted && optIndex === q.correctAnswerIndex,
                    incorrect:
                      assessmentSubmitted &&
                      selectedAnswers[q.id] === optIndex &&
                      optIndex !== q.correctAnswerIndex,
                  },
                ]"
              >
                <input
                  type="radio"
                  :name="'quiz-ans-' + q.id"
                  :value="optIndex"
                  :checked="selectedAnswers[q.id] === optIndex"
                  @change="selectAnswer(q.id, optIndex)"
                />
                <span class="option-text">{{ opt }}</span>
                <span
                  v-if="
                    assessmentSubmitted && optIndex === q.correctAnswerIndex
                  "
                  class="feedback-badge correct-badge"
                  >✓ Correct</span
                >
                <span
                  v-else-if="
                    assessmentSubmitted &&
                    selectedAnswers[q.id] === optIndex &&
                    optIndex !== q.correctAnswerIndex
                  "
                  class="feedback-badge incorrect-badge"
                  >✕ Incorrect</span
                >
              </label>
            </div>

            <!-- Instant Explanatory Feedback Hint -->
            <div
              v-if="
                assessmentSubmitted &&
                selectedAnswers[q.id] !== undefined &&
                selectedAnswers[q.id] !== q.correctAnswerIndex &&
                q.hint
              "
              class="instant-hint-box"
            >
              <span class="hint-icon"
                ><ClinicalIcon name="sparkles" :size="16"
              /></span>
              <span class="hint-text"
                ><strong>Feedback Hint:</strong> {{ q.hint }}</span
              >
            </div>
          </fieldset>
        </div>
      </div>

      <!-- Assessment Actions Footer -->
      <div class="assessment-footer">
        <button
          type="button"
          class="btn btn-secondary btn-reset-quiz"
          @click="resetAssessment"
        >
          Reset Answers
        </button>

        <button
          type="button"
          class="btn btn-primary btn-submit-answers"
          @click="submitAssessment"
        >
          Check Answers & Evaluate
        </button>

        <button
          v-if="assessmentSubmitted && evaluationResult.passed"
          id="btn-proceed-signature"
          type="button"
          class="btn btn-success btn-proceed-signature"
          @click="proceedToSignature"
        >
          Proceed to eSignature
        </button>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, reactive } from "vue";
import { ClinicalIconButton, ClinicalIcon } from "ui";
import { useEconsentStore } from "../../stores/econsent.js";
import QuizTemplateDrawer from "./QuizTemplateDrawer.vue";

const emit = defineEmits(["quiz-passed", "proceed-to-sign"]);

const econsentStore = useEconsentStore();

const activeMode = ref("authoring");
const isDrawerOpen = ref(false);
const selectedAnswers = reactive({});
const assessmentSubmitted = ref(false);
const evaluationResult = reactive({
  score: 0,
  passed: false,
  correctCount: 0,
  total: 0,
});

const setMode = (mode) => {
  activeMode.value = mode;
};

// --- Drawer Operations ---
const openTemplateDrawer = () => {
  isDrawerOpen.value = true;
};

const closeTemplateDrawer = () => {
  isDrawerOpen.value = false;
};

const handleImportTemplates = (selectedTemplates) => {
  econsentStore.batchImportQuizQuestions(selectedTemplates);
  isDrawerOpen.value = false;
};

// --- Authoring Operations ---
const addQuestion = () => {
  const newQuestion = {
    id: `q-${Date.now()}`,
    text: "",
    options: ["", ""],
    correctAnswerIndex: 0,
    hint: "",
    translations: {
      en: { text: "", options: ["", ""], hint: "" },
    },
  };
  econsentStore.quizQuestions.push(newQuestion);
};

const removeQuestion = (index) => {
  econsentStore.quizQuestions.splice(index, 1);
};

const addOption = (qIndex) => {
  econsentStore.quizQuestions[qIndex].options.push("");
  updateTranslation(econsentStore.quizQuestions[qIndex]);
};

const removeOption = (qIndex, optIndex) => {
  const q = econsentStore.quizQuestions[qIndex];
  if (q.options.length > 2) {
    q.options.splice(optIndex, 1);
    if (q.correctAnswerIndex >= q.options.length) {
      q.correctAnswerIndex = q.options.length - 1;
    }
    updateTranslation(q);
  }
};

const updateTranslation = (q) => {
  const lang = econsentStore.activeLanguage || "en";
  if (!q.translations) {
    q.translations = {};
  }
  q.translations[lang] = {
    text: q.text,
    options: [...q.options],
    hint: q.hint,
  };
};

// --- Interactive Assessment Operations ---
const selectAnswer = (questionId, optionIndex) => {
  selectedAnswers[questionId] = optionIndex;
};

const submitAssessment = () => {
  const result = econsentStore.evaluateQuiz(selectedAnswers);
  evaluationResult.score = result.score;
  evaluationResult.passed = result.passed;
  evaluationResult.correctCount = result.correctCount;
  evaluationResult.total = result.total;
  assessmentSubmitted.value = true;

  if (result.passed) {
    emit("quiz-passed", result);
  }
};

const resetAssessment = () => {
  Object.keys(selectedAnswers).forEach((k) => delete selectedAnswers[k]);
  assessmentSubmitted.value = false;
  evaluationResult.score = 0;
  evaluationResult.passed = false;
  evaluationResult.correctCount = 0;
  evaluationResult.total = 0;
  econsentStore.resetQuiz();
};

const proceedToSignature = () => {
  emit("proceed-to-sign");
};

// Expose state for unit testing
defineExpose({
  activeMode,
  isDrawerOpen,
  selectedAnswers,
  assessmentSubmitted,
  evaluationResult,
  submitAssessment,
  resetAssessment,
  setMode,
  openTemplateDrawer,
  closeTemplateDrawer,
  handleImportTemplates,
});
</script>

<style scoped>
.comprehension-quiz-builder-container {
  display: flex;
  flex-direction: column;
  gap: 16px;
  background-color: var(--semantic-color-surface);
  padding: 20px;
  border: 1px solid var(--border);
  border-radius: 8px;
}

.quiz-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  border-bottom: 1px solid var(--border);
  padding-bottom: 16px;
  flex-wrap: wrap;
  gap: 12px;
}

.header-titles h2,
.header-titles h3 {
  margin: 0 0 4px 0;
  font-size: 1.2rem;
  color: var(--neutral-dark);
}

.subtitle {
  margin: 0;
  font-size: 0.85rem;
  color: var(--semantic-color-text-secondary);
}

.header-actions {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}

.mode-tabs {
  display: flex;
  background-color: var(--neutral-light);
  padding: 4px;
  border-radius: 6px;
  border: 1px solid var(--border);
  gap: 4px;
}

.mode-tab-btn {
  padding: 6px 12px;
  font-size: 0.85rem;
  font-weight: 600;
  border: none;
  background: transparent;
  border-radius: 4px;
  cursor: pointer;
  color: var(--neutral-dark);
  transition:
    background-color 0.2s,
    border-color 0.2s,
    color 0.2s;
}

.mode-tab-btn.active {
  background-color: var(--semantic-color-surface);
  color: var(--primary);
  box-shadow: var(--shadow-sm);
}

.mode-tab-btn.active:focus-visible {
  box-shadow: 0 0 0 2px
    var(--focus-ring-halo-color, var(--semantic-color-text-on-solid));
}

.threshold-control {
  display: flex;
  align-items: center;
  gap: 8px;
}

.threshold-control label {
  font-weight: 600;
  font-size: 0.85rem;
  color: var(--neutral-dark);
}

.threshold-input-wrapper {
  display: flex;
  align-items: center;
  position: relative;
}

.threshold-input {
  width: 75px;
  padding: 6px 16px 6px 8px;
  text-align: right;
  font-weight: bold;
}

.percentage-symbol {
  position: absolute;
  right: 6px;
  font-weight: bold;
  font-size: 0.85rem;
  pointer-events: none;
  color: var(--semantic-color-text-secondary);
}

/* Authoring Mode Styles */
.authoring-view,
.interactive-view {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.questions-list,
.assessment-questions-list {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.no-questions {
  text-align: center;
  color: var(--semantic-color-text-secondary);
  font-style: italic;
  padding: 20px 0;
}

.question-item,
.assessment-question-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 16px;
  background-color: var(--neutral-light);
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.question-item-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.question-item-header h3,
.question-item-header h4 {
  margin: 0;
  color: var(--text-main);
  font-size: 0.95rem;
}

.btn-delete {
  background-color: transparent;
  color: var(--error);
  border: none;
  cursor: pointer;
  font-weight: bold;
  font-size: 0.8rem;
  padding: 4px 8px;
  border-radius: 4px;
}

.btn-delete:hover {
  background-color: var(--semantic-color-error-bg-soft);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-group label {
  font-weight: 600;
  font-size: 0.85rem;
  color: var(--neutral-dark);
}

.form-control {
  padding: 8px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  font-size: 0.9rem;
}

.options-builder {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.options-builder label {
  font-weight: 600;
  font-size: 0.85rem;
  color: var(--neutral-dark);
}

.option-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.option-row input[type="radio"] {
  width: var(--semantic-control-target-min, 24px);
  height: var(--semantic-control-target-min, 24px);
  cursor: pointer;
}

.option-input {
  flex: 1;
}

.btn-remove-opt {
  background-color: transparent;
  color: var(--semantic-color-text-secondary);
  border: none;
  font-size: 1.1rem;
  cursor: pointer;
  padding: 4px 8px;
}

.btn-remove-opt:hover:not(:disabled) {
  color: var(--error);
}

.btn-remove-opt:disabled {
  cursor: not-allowed;
  opacity: 0.5;
}

.btn-small {
  align-self: flex-start;
  font-size: 0.8rem;
  padding: 4px 8px;
}

.hint-group {
  border-top: 1px dashed var(--border);
  padding-top: 12px;
}

.authoring-actions {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.btn-add-question {
  align-self: flex-start;
}

/* Interactive Assessment Styles */
.assessment-instructions {
  background-color: var(--semantic-color-info-bg);
  border-left: 4px solid var(--primary);
  padding: 12px 16px;
  border-radius: 4px;
  font-size: 0.9rem;
  color: var(--semantic-color-info);
}

.assessment-instructions p {
  margin: 0;
}

.assessment-result-card {
  display: flex;
  gap: 16px;
  padding: 16px;
  border-radius: 8px;
  align-items: flex-start;
}

.assessment-result-card.passed {
  background-color: var(--semantic-color-success-bg-soft);
  border: 1px solid var(--semantic-color-success-border-soft);
  color: var(--semantic-color-success-dark);
}

.assessment-result-card.failed {
  background-color: var(--semantic-color-error-bg-soft);
  border: 1px solid var(--semantic-color-error-border-soft);
  color: var(--semantic-color-error-text-dark);
}

.result-icon {
  font-size: 2rem;
}

.result-details {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.result-title {
  margin: 0;
  font-size: 1.1rem;
  font-weight: bold;
}

.result-score,
.result-message {
  margin: 0;
  font-size: 0.9rem;
  line-height: 1.4;
}

.question-fieldset {
  border: none;
  padding: 0;
  margin: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.question-legend {
  font-weight: 600;
  font-size: 1rem;
  color: var(--neutral-dark);
  margin-bottom: 8px;
  display: flex;
  gap: 8px;
}

.q-number {
  color: var(--text-main);
}

.assessment-options-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.assessment-option-label {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 10px 14px;
  background-color: var(--semantic-color-surface);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
  transition:
    background-color 0.2s,
    border-color 0.2s;
  font-size: 0.9rem;
}

.assessment-option-label:hover {
  background-color: var(--semantic-color-surface-muted);
  border-color: var(--semantic-color-border-control);
}

.assessment-option-label.selected {
  border-color: var(--primary);
  background-color: var(--semantic-color-info-bg-soft);
}

.assessment-option-label.correct {
  border-color: var(--semantic-color-success);
  background-color: var(--semantic-color-success-bg-soft);
  font-weight: 600;
}

.assessment-option-label.incorrect {
  border-color: var(--semantic-color-error);
  background-color: var(--semantic-color-error-bg-soft);
}

.assessment-option-label input[type="radio"] {
  width: var(--semantic-control-target-min, 24px);
  height: var(--semantic-control-target-min, 24px);
  cursor: pointer;
}

.option-text {
  flex: 1;
}

.feedback-badge {
  font-size: 0.75rem;
  font-weight: bold;
  padding: 2px 8px;
  border-radius: 4px;
}

.correct-badge {
  background-color: var(--semantic-color-success-bg);
  color: var(--semantic-color-success);
}

.incorrect-badge {
  background-color: var(--semantic-color-error-bg);
  color: var(--semantic-color-error);
}

.instant-hint-box {
  display: flex;
  gap: 8px;
  align-items: center;
  background-color: var(--semantic-color-warning-bg-soft);
  border: 1px solid var(--semantic-color-warning-bg-badge);
  color: var(--semantic-color-warning-text);
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 0.85rem;
  margin-top: 4px;
}

.assessment-footer {
  display: flex;
  justify-content: flex-end;
  gap: 12px;
  border-top: 1px solid var(--border);
  padding-top: 16px;
  flex-wrap: wrap;
}

.btn-success {
  background-color: var(--semantic-color-success-interactive);
  color: var(--semantic-color-text-on-solid);
  border: none;
}

.btn-success:hover {
  background-color: var(--semantic-color-success);
}
</style>
