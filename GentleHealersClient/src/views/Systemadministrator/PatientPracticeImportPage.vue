<template>
  <div class="patient-practice-import-page">
    <main class="import-main">
      <h1 id="page-title" tabindex="0" aria-describedby="page-introduction">{{ text.title }}</h1>
      <p id="page-introduction" class="introduction" tabindex="0">{{ text.introduction }}</p>

      <section class="import-card" aria-labelledby="upload-heading" :aria-busy="isLoading">
        <label class="file-label" for="patient-practice-import-file">{{ text.fileLabel }}</label>
        <input
          id="patient-practice-import-file"
          ref="fileInput"
          class="visually-hidden"
          type="file"
          name="file"
          tabindex="-1"
          :accept="patientPracticeImportAccept"
          :disabled="isLoading"
          @change="selectFile"
        />
        <div class="file-selection">
          <span class="selected-file" :class="{ 'has-file': selectedFile }" aria-live="polite">
            {{ selectedFile?.name || text.filePlaceholder }}
          </span>
          <button class="secondary-button" type="button" aria-describedby="file-help" :disabled="isLoading" @click="openFilePicker">
            {{ text.chooseFile }}
          </button>
        </div>
        <p id="file-help" class="file-help">{{ text.fileHelp }}</p>
        <p v-if="fileError" class="inline-error" role="alert">{{ fileError }}</p>

        <div class="actions">
          <button class="primary-button" type="button" :disabled="!canImport" @click="importFile">
            <LoaderCircle v-if="action === 'import'" class="loading-icon" :size="18" aria-hidden="true" />
            {{ action === 'import' ? text.importing : text.importButton }}
          </button>
        </div>
      </section>

      <section
        v-if="errorMessage"
        ref="feedback"
        class="feedback-card error-card"
        role="alert"
        tabindex="-1"
        aria-live="assertive"
      >
        <CircleAlert :size="20" aria-hidden="true" />
        <div>
          <p>{{ errorMessage }}</p>
          <div v-if="validationErrors.length" class="error-list">
            <ul>
              <li v-for="(item, index) in validationErrors" :key="`${item.rowNumber}-${item.field}-${index}`">
                <span v-if="item.rowNumber">Rij {{ item.rowNumber }} · </span>
                <strong>{{ item.field }}:</strong> {{ item.message }}
              </li>
            </ul>
          </div>
        </div>
      </section>

      <p class="visually-hidden" role="status" aria-live="polite" aria-atomic="true">{{ successAnnouncement }}</p>

      <section v-if="importResult" class="result-card" aria-labelledby="result-heading">
        <div class="section-heading">
          <Check :size="22" aria-hidden="true" />
          <h2 id="result-heading">{{ text.successTitle }}</h2>
        </div>
        <p id="result-message">{{ importResult.message }}</p>
        <dl id="result-counts" class="summary-grid result-grid">
          <div><dt>{{ text.importedCount }}</dt><dd>{{ importResult.importedCount }}</dd></div>
          <div><dt>{{ text.sentCount }}</dt><dd>{{ importResult.invitationEmailsSent }}</dd></div>
          <div><dt>{{ text.failedCount }}</dt><dd>{{ importResult.invitationEmailsFailed }}</dd></div>
        </dl>
        <p v-if="importResult.invitationEmailsFailed > 0" class="warning-message">{{ text.sessionStorageWarning }}</p>
      </section>

    </main>
  </div>
</template>

<script setup>
import { computed, nextTick, ref } from 'vue'
import { Check, CircleAlert, LoaderCircle } from 'lucide-vue-next'
import text from '@/features/patientPracticeImport/nl.json'
import {
  importPatientPractice,
  getPatientPracticeImportError,
  patientPracticeImportAccept,
  validatePatientPracticeImportFile,
} from '@/services/patientPracticeImport'

const selectedFile = ref(null)
const importResult = ref(null)
const validationErrors = ref([])
const isLoading = ref(false)
const action = ref('')
const feedback = ref(null)
const errorMessage = ref('')
const successAnnouncement = ref('')
const fileInput = ref(null)

const fileError = computed(() => selectedFile.value ? validatePatientPracticeImportFile(selectedFile.value) : '')
const canImport = computed(() => Boolean(selectedFile.value) && !fileError.value && !isLoading.value)

function selectFile(event) {
  selectedFile.value = event.target.files?.[0] ?? null
  importResult.value = null
  validationErrors.value = []
  errorMessage.value = fileError.value
  successAnnouncement.value = ''
  event.target.value = ''
}

function openFilePicker() {
  if (!isLoading.value) fileInput.value?.click()
}

async function importFile() {
  errorMessage.value = validatePatientPracticeImportFile(selectedFile.value)
  importResult.value = null
  validationErrors.value = []
  successAnnouncement.value = ''
  if (errorMessage.value) return

  action.value = 'import'
  isLoading.value = true
  try {
    importResult.value = await importPatientPractice(selectedFile.value)
    successAnnouncement.value = [
      text.successTitle,
      importResult.value.message,
      `${text.importedCount}: ${importResult.value.importedCount}`,
      `${text.sentCount}: ${importResult.value.invitationEmailsSent}`,
      `${text.failedCount}: ${importResult.value.invitationEmailsFailed}`,
      importResult.value.invitationEmailsFailed > 0 ? text.sessionStorageWarning : '',
    ].filter(Boolean).join('. ')
  } catch (error) {
    const errors = error.response?.data?.errors
    if (Array.isArray(errors)) {
      validationErrors.value = errors
      errorMessage.value = text.validationError
    } else errorMessage.value = getPatientPracticeImportError(error)
  } finally {
    isLoading.value = false
    action.value = ''
    await focusFeedback()
  }
}

async function focusFeedback() {
  await nextTick()
  if (feedback.value) feedback.value.focus()
}

</script>

<style scoped>
.patient-practice-import-page {
  min-height: calc(100svh - 60px);
  padding: 24px 16px 48px;
  background: #eaf4fd;
  color: #12366a;
  font-family: Arial, sans-serif;
  line-height: 1.5;
}

.import-main { width: min(1120px, 100%); margin: 0 auto; }
h1 { margin: 0 0 8px; font-size: 1.75rem; }
h2 { margin: 0; font-size: 1.2rem; }
h3 { margin: 20px 0 8px; font-size: 1rem; }
.introduction { max-width: 860px; margin: 0 0 20px; }
.import-card, .preview-card, .result-card, .feedback-card {
  margin-top: 16px; border: 1px solid #9aacc3; border-radius: 10px; padding: 20px; background: #fff;
}
.import-card > h2 { margin-bottom: 12px; }
.secondary-button, .primary-button {
  min-height: 42px; border: 2px solid #12366a; border-radius: 8px; padding: 8px 14px;
  font: inherit; font-weight: 700; cursor: pointer;
}
.secondary-button { display: inline-flex; align-items: center; justify-content: center; gap: 8px; background: #fff; color: #12366a; }
.file-label { display: block; margin: 20px 0 6px; font-weight: 700; }
.file-selection { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: 12px; }
.selected-file { display: flex; align-items: center; min-height: 42px; border: 1px solid #9aacc3; border-radius: 8px; padding: 8px 12px; color: #64748b; overflow-wrap: anywhere; }
.selected-file.has-file { color: #12366a; }
.file-help { margin: 8px 0 16px; color: #344967; }
.actions { display: flex; flex-wrap: wrap; gap: 12px; }
.primary-button { display: inline-flex; align-items: center; justify-content: center; gap: 8px; background: #12366a; color: #fff; }
button:disabled { cursor: not-allowed; opacity: .55; }
button:focus-visible { outline: 3px solid #0876d1; outline-offset: 3px; }
h1:focus-visible, .introduction:focus-visible { outline: 3px solid #0876d1; outline-offset: 4px; }
.inline-error, .error-card { color: #7b2020; }
.inline-error { margin: 4px 0 12px; font-weight: 700; }
.section-heading { display: flex; align-items: center; gap: 10px; }
.preview-ready { color: #155d36; font-weight: 700; }
.preview-invalid { color: #7b2020; font-weight: 700; }
.summary-grid { display: flex; flex-wrap: wrap; gap: 12px 32px; margin: 16px 0; }
.summary-grid div { min-width: 160px; }
dt { color: #344967; font-size: .9rem; }
dd { margin: 2px 0 0; font-weight: 700; }
.error-list { margin: 12px 0; border-left: 4px solid #b42318; padding: 8px 12px; background: #fff5f4; color: #6f1d1b; }
.error-list ul { margin: 8px 0 0; padding-left: 20px; }
.error-list li + li { margin-top: 6px; }
.table-scroll { overflow-x: auto; }
table { width: 100%; border-collapse: collapse; text-align: left; }
th, td { border-bottom: 1px solid #d5deea; padding: 10px 12px; vertical-align: top; }
th { background: #f3f7fb; }
.result-card { border-color: #9ac9ac; }
.result-card:focus { outline: 3px solid #0876d1; outline-offset: 3px; }
.result-card .section-heading { color: #155d36; }
.warning-message { border-left: 4px solid #b26a00; padding: 8px 12px; color: #6b4300; background: #fff9e9; }
.error-card { display: flex; align-items: flex-start; gap: 10px; border-color: #b42318; }
.error-card p { margin: 0; }
.error-card:focus { outline: 3px solid #b42318; outline-offset: 3px; }
.visually-hidden { position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden; clip: rect(0, 0, 0, 0); white-space: nowrap; border: 0; }
.loading-icon { animation: spin 1s linear infinite; }
@keyframes spin { to { transform: rotate(360deg); } }
@media (max-width: 640px) {
  .import-card, .preview-card, .result-card { padding: 16px; }
  .file-selection { grid-template-columns: minmax(0, 1fr); }
  .secondary-button, .primary-button { width: 100%; }
  .actions { display: grid; }
}
@media (prefers-reduced-motion: reduce) { .loading-icon { animation: none; } }
</style>
