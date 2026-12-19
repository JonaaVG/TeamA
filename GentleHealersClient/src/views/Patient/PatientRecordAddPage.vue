<template>
  <main class="min-h-screen bg-blue-50/70 p-4 sm:p-6">
    <div class="mx-auto max-w-4xl">
      <h1 id="page-title" tabindex="-1" class="mb-5 text-2xl font-bold text-blue-950">
        {{ isNurse ? t.addTitleNurse : t.addTitle }}
      </h1>

      <p v-if="isLoading" role="status" class="mb-4 text-sm text-slate-600">{{ t.patientLoading }}</p>
      <p class="sr-only" role="status" aria-live="polite" aria-atomic="true">{{ patientAnnouncement }}</p>
      <p v-if="!isLoading && pageError" role="alert" class="mb-4 rounded-lg border border-red-700 bg-red-50 p-3 text-sm font-medium text-red-900">
        {{ pageError }}
      </p>

      <template v-else>
        <section aria-labelledby="selected-patient-heading" class="mb-4 rounded-xl border border-slate-300 bg-white p-4">
          <h2 id="selected-patient-heading" class="mb-2 text-sm font-bold text-blue-950">{{ t.selectedPatient }}</h2>
          <div class="grid gap-2 text-sm sm:grid-cols-2">
            <p class="font-semibold text-blue-950">{{ patient.fullName }}</p>
            <p class="break-all text-slate-700">{{ patient.email }}</p>
          </div>
        </section>

        <form @submit.prevent="save" novalidate class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
          <h2 class="mb-4 text-lg font-bold text-blue-950">{{ t.formHeading }}</h2>

          <div class="mb-4">
            <label for="record-type" class="mb-1 block text-sm font-semibold text-slate-800">{{ t.typeLabel }}</label>
            <select id="record-type" v-model="form.type" :disabled="isSaving" :class="inputClass">
              <option v-for="(label, type) in t.itemTypes" :key="type" :value="type">{{ label }}</option>
            </select>
          </div>

          <div class="mb-4">
            <label for="record-title" class="mb-1 block text-sm font-semibold text-slate-800">{{ t.titleLabel }}</label>
            <input ref="titleInput" id="record-title" v-model="form.title" type="text" maxlength="200" required
              :aria-invalid="titleHasError ? 'true' : 'false'" :aria-describedby="titleHasError ? 'record-form-error' : undefined"
              :disabled="isSaving" :class="inputClass" />
          </div>

          <div class="mb-5">
            <label for="record-content" class="mb-1 block text-sm font-semibold text-slate-800">{{ t.noteLabel }}</label>
            <textarea ref="contentInput" id="record-content" v-model="form.content" rows="5" maxlength="500" :disabled="isSaving" :required="form.type !== 'Document' || !form.file"
              :aria-invalid="contentHasError ? 'true' : 'false'"
              :aria-describedby="contentHasError ? 'record-content-count record-form-error' : 'record-content-count'" :class="inputClass" />
            <p id="record-content-count" class="mt-1 text-right text-xs text-slate-600" aria-live="polite">
              {{ form.content.length }}/500
            </p>
          </div>

          <div class="mb-5">
            <label for="record-file" class="mb-1 block text-sm font-semibold text-slate-800">{{ t.attachmentOptional }}</label>
            <div class="flex flex-col gap-3 sm:flex-row sm:items-center">
              <p class="min-w-0 flex-1 break-all rounded-lg border border-slate-300 px-3 py-2.5 text-sm text-slate-600" aria-live="polite">
                {{ form.file?.name || t.noFileChosen }}
              </p>
              <input ref="fileInput" id="record-file" class="peer sr-only" type="file" :accept="acceptedExtensions"
                :disabled="isSaving" @change="onFileChange" />
              <label for="record-file" :class="['cursor-pointer rounded-lg border border-blue-800 px-4 py-2.5 text-center text-sm font-bold text-blue-950 hover:bg-blue-50 peer-focus-visible:outline peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-blue-700', isSaving && 'pointer-events-none opacity-50']">
                {{ t.chooseFile }}
              </label>
              <button v-if="form.file" type="button" :disabled="isSaving" class="text-sm font-semibold text-blue-900 underline" @click="form.file = null">
                {{ t.removeFile }}
              </button>
            </div>
            <p class="mt-2 text-xs text-slate-600">{{ t.allowedFiles }}</p>
          </div>

          <p v-if="formError" id="record-form-error" role="alert" class="mb-4 rounded-lg border border-red-700 bg-red-50 p-3 text-sm font-medium text-red-900">
            {{ formError }}
          </p>

          <div class="flex flex-col-reverse justify-between gap-3 sm:flex-row sm:items-center">
            <button type="button" :disabled="isSaving" class="rounded-lg border border-slate-400 px-5 py-2.5 text-sm font-bold text-blue-950 hover:bg-slate-50 disabled:opacity-50" @click="goBack">
              {{ t.cancel }}
            </button>
            <button type="submit" :disabled="isSaving" class="rounded-lg bg-blue-950 px-6 py-2.5 text-sm font-bold text-white hover:bg-blue-900 disabled:opacity-50">
              {{ isSaving ? t.saving : t.save }}
            </button>
          </div>
        </form>
      </template>
    </div>
  </main>
</template>

<script setup>
import { computed, nextTick, onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { parseJwt } from '@/services/JwtParser.js'
import { getPatientRecordPatient, savePatientRecordItem } from '@/services/patientDocuments'
import { useToast } from '@/features/shared/useToast.js'
import nl from '@/features/patients/nl.json'

const props = defineProps({ patientId: { type: Number, required: true } })
const router = useRouter()
const { showToast } = useToast()
const t = nl.record
const claims = computed(() => {
  const token = localStorage.getItem('token')
  return token ? parseJwt(token) : null
})
const isNurse = computed(() => claims.value?.role === 'Nurse')
const acceptedExtensions = '.pdf,.jpg,.jpeg,.png,.gif,.bmp,.webp,.doc,.docx,.xls,.xlsx,.ppt,.pptx'
const inputClass = 'w-full rounded-lg border border-slate-400 bg-white px-3 py-2.5 text-sm text-slate-800 focus:border-blue-950 focus:outline-none focus:ring-1 focus:ring-blue-950 disabled:bg-slate-100'
const fileInput = ref(null)
const titleInput = ref(null)
const contentInput = ref(null)
const isLoading = ref(true)
const isSaving = ref(false)
const pageError = ref('')
const formError = ref('')
const patientAnnouncement = ref('')
const titleHasError = computed(() => formError.value === t.titleRequired)
const contentHasError = computed(() => formError.value === t.documentNeedsContentOrFile)
const patient = reactive({ fullName: '', email: '' })
const form = reactive({ type: 'Document', title: '', content: '', file: null })
const maximumFileSize = 10 * 1024 * 1024
const allowedExtensions = new Set(acceptedExtensions.split(',').map((extension) => extension.toLowerCase()))

const goBack = () => isNurse.value
  ? router.push({ name: 'searchpatient' })
  : router.push({ name: 'patient-record', params: { patientId: props.patientId } })

onMounted(async () => {
  try {
    const data = await getPatientRecordPatient(props.patientId)
    patient.fullName = `${data.firstName} ${data.lastName}`.trim()
    patient.email = data.email
    patientAnnouncement.value = `${t.selectedPatient}: ${patient.fullName}. ${patient.email}`
  } catch (error) {
    pageError.value = error.response?.status === 403
      ? (isNurse.value ? t.nursePatientLoadError : t.noPatientAccess)
      : error.response?.data?.message || t.patientLoadError
  } finally {
    isLoading.value = false
    await nextTick()
    document.getElementById('page-title')?.focus()
  }
})

function onFileChange(event) {
  formError.value = ''
  const file = event.target.files?.[0] ?? null
  if (!file) return
  const extension = `.${file.name.split('.').pop()}`.toLowerCase()
  if (!allowedExtensions.has(extension)) {
    form.file = null
    formError.value = t.invalidFileType
    event.target.value = ''
    return
  }
  if (file.size > maximumFileSize) {
    form.file = null
    formError.value = t.fileTooLarge
    event.target.value = ''
    return
  }
  form.file = file
}

async function save() {
  formError.value = ''
  if (!form.title.trim()) {
    formError.value = t.titleRequired
    titleInput.value?.focus()
    return
  }
  if (!form.content.trim() && (form.type !== 'Document' || !form.file)) {
    formError.value = t.documentNeedsContentOrFile
    contentInput.value?.focus()
    return
  }

  isSaving.value = true
  try {
    await savePatientRecordItem(props.patientId, {
      type: form.type,
      title: form.title.trim(),
      content: form.content.trim(),
      file: form.file,
    })
    showToast(t.added, 'success')
    goBack()
  } catch (error) {
    formError.value = error.response?.data?.message || t.saveError
  } finally {
    isSaving.value = false
  }
}
</script>
