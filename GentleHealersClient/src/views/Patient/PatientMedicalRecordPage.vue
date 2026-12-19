<template>
  <main class="min-h-screen bg-blue-50/70 p-4 sm:p-6">
    <div class="mx-auto max-w-7xl">
      <header class="mb-5 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 id="page-title" tabindex="-1" class="text-2xl font-bold text-blue-950">
            {{ t.title }}
          </h1>
        </div>
      </header>

      <p v-if="isLoading" role="status" class="mb-4 text-sm text-slate-600">{{ t.loading }}</p>
      <p v-else-if="errorMessage" role="alert" class="mb-4 text-sm font-medium text-red-700">{{ errorMessage }}</p>

      <div v-else-if="patientId" class="flex flex-col gap-4">
        <section v-if="patientName" aria-labelledby="record-patient-heading" class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
          <h2 id="record-patient-heading" class="mb-2 text-sm font-bold text-blue-950">{{ t.selectedPatient }}</h2>
          <div class="grid gap-2 text-sm sm:grid-cols-2">
            <p class="break-words font-semibold text-blue-950">{{ patientName }}</p>
            <p class="break-all text-slate-700">{{ patientEmail }}</p>
          </div>
        </section>
        <PatientMedicationList :patient-id="patientId" />
        <PatientAllergyList :patient-id="patientId" />

        <section v-if="isProvider" aria-labelledby="history-heading" class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
          <h2 id="history-heading" class="mb-3 text-lg font-bold text-blue-950">{{ t.historyHeading }}</h2>
          <p v-if="historyError" role="alert" class="text-sm font-medium text-red-700">{{ t.historyLoadError }}</p>
          <p v-else-if="!treatments.length" class="text-sm text-slate-500">{{ t.historyEmpty }}</p>
          <ul v-else class="divide-y divide-slate-200">
            <li v-for="treatment in treatments" :key="treatment.appointmentTreatmentId" class="flex flex-wrap gap-x-4 py-2 text-sm">
              <time :datetime="treatment.startTime" class="text-slate-600">{{ formatDate(treatment.startTime) }}</time>
              <span class="font-semibold text-blue-950">{{ treatment.description }}</span>
            </li>
          </ul>
        </section>

        <section aria-labelledby="documents-heading" class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
          <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
            <h2 id="documents-heading" class="text-lg font-bold text-blue-950">{{ t.documentsHeading }}</h2>
            <RouterLink v-if="isProvider" :to="{ name: 'patient-record-add', params: { patientId } }"
              class="rounded-lg bg-blue-950 px-4 py-2 text-sm font-bold text-white hover:bg-blue-900">
              + {{ t.addButton }}
            </RouterLink>
          </div>

          <p v-if="documentsLoading" role="status" class="text-sm text-slate-500">{{ t.documentsLoading }}</p>
          <p v-else-if="documentsError" role="alert" class="text-sm font-medium text-red-700">{{ documentsError }}</p>
          <p v-else-if="documents.length === 0" class="text-sm text-slate-500">{{ t.documentsEmpty }}</p>

          <ul v-else class="flex flex-col gap-2">
            <li v-for="document in visibleDocuments" :key="document.recordItemId"
              class="grid grid-cols-1 items-center gap-2 rounded-lg border border-slate-200 p-3 sm:grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto]">
              <div>
                <p class="font-bold text-blue-950">{{ document.title }}</p>
                <p class="text-xs text-slate-600">{{ t.itemTypes[document.type] }} · {{ formatDate(document.createdAt) }}</p>
              </div>
              <div>
                <p class="text-xs font-bold text-blue-950">{{ t.attachment }}</p>
                <p class="text-xs text-slate-600">{{ document.fileName ? t.attachmentAvailable : t.noAttachment }}</p>
              </div>
              <div v-if="document.fileName">
                <RouterLink :to="{ name: 'patient-document-detail', params: { patientId, recordItemId: document.recordItemId } }"
                  :aria-label="`${t.viewDocument}: ${document.title}`"
                  class="rounded-lg border border-blue-800 px-4 py-2 text-sm font-bold text-blue-950 hover:bg-blue-50">
                  {{ t.viewDocument }}
                </RouterLink>
              </div>
              <RouterLink v-else :to="{ name: 'patient-document-detail', params: { patientId, recordItemId: document.recordItemId } }"
                :aria-label="`${t.viewDocument}: ${document.title}`"
                class="rounded-lg border border-blue-800 px-4 py-2 text-center text-sm font-bold text-blue-950 hover:bg-blue-50">
                {{ t.viewDocument }}
              </RouterLink>
            </li>
          </ul>

          <nav
            v-if="!documentsLoading && !documentsError && documentPageCount > 1"
            class="mt-4 flex flex-wrap items-center justify-between gap-3 border-t border-slate-200 pt-4"
            :aria-label="t.documentsPaginationLabel"
          >
            <button
              type="button"
              :disabled="documentPage <= 1"
              class="rounded-lg border border-blue-800 px-4 py-2 text-sm font-bold text-blue-950 hover:bg-blue-50 disabled:cursor-not-allowed disabled:opacity-50"
              @click="goToDocumentPage(documentPage - 1)"
            >
              {{ t.documentsPreviousPage }}
            </button>
            <span class="text-sm text-slate-700" aria-live="polite">
              {{ t.documentsPageOf.replace('{page}', String(documentPage)).replace('{total}', String(documentPageCount)) }}
            </span>
            <button
              type="button"
              :disabled="documentPage >= documentPageCount"
              class="rounded-lg border border-blue-800 px-4 py-2 text-sm font-bold text-blue-950 hover:bg-blue-50 disabled:cursor-not-allowed disabled:opacity-50"
              @click="goToDocumentPage(documentPage + 1)"
            >
              {{ t.documentsNextPage }}
            </button>
          </nav>
        </section>
      </div>
    </div>
  </main>
</template>

<script setup>
import { computed, onMounted, ref } from 'vue'
import PatientMedicationList from '@/components/Patient/PatientMedicationList.vue'
import PatientAllergyList from '@/components/Patient/PatientAllergyList.vue'
import nl from '@/features/patients/nl.json'
import { getPatientProfile } from '@/services/patientProfile'
import { getPatientRecordItems, getPatientRecordPatient, getPatientTreatmentHistory } from '@/services/patientDocuments'
import { parseJwt } from '@/services/JwtParser.js'

const t = nl.record
const props = defineProps({ patientId: { type: [Number, String], default: null } })
const patientId = ref(props.patientId ? Number(props.patientId) : null)
const patientName = ref('')
const patientEmail = ref('')
const isLoading = ref(true)
const errorMessage = ref('')
const treatments = ref([])
const historyError = ref(false)
const documents = ref([])
const documentsLoading = ref(false)
const documentsError = ref('')
const documentPage = ref(1)
const documentPageSize = 5
const documentPageCount = computed(() => Math.max(1, Math.ceil(documents.value.length / documentPageSize)))
const visibleDocuments = computed(() => {
  const start = (documentPage.value - 1) * documentPageSize
  return documents.value.slice(start, start + documentPageSize)
})
const claims = computed(() => {
  const token = localStorage.getItem('token')
  return token ? parseJwt(token) : null
})
const isProvider = computed(() =>
  Boolean(props.patientId) && ['GeneralPractitioner', 'Specialist'].includes(claims.value?.role),
)

const formatDate = (value) => new Date(value).toLocaleDateString('nl-NL')

function goToDocumentPage(page) {
  if (page < 1 || page > documentPageCount.value) return
  documentPage.value = page
}

async function loadTreatmentHistory() {
  if (!isProvider.value) return
  try {
    treatments.value = await getPatientTreatmentHistory(patientId.value)
  } catch {
    historyError.value = true
  }
}

async function loadDocuments() {
  documentsLoading.value = true
  documentsError.value = ''
  documentPage.value = 1
  try {
    documents.value = await getPatientRecordItems(patientId.value)
  } catch (error) {
    documentsError.value = error.response?.data?.message || t.documentsLoadError
  } finally {
    documentsLoading.value = false
  }
}

onMounted(async () => {
  try {
    if (!patientId.value) {
      const profile = await getPatientProfile()
      patientId.value = profile.patientId
      patientName.value = `${profile.firstName ?? ''} ${profile.lastName ?? ''}`.trim()
      patientEmail.value = profile.email ?? ''
      if (!patientId.value) errorMessage.value = t.profileMissing
    } else {
      const profile = await getPatientRecordPatient(patientId.value)
      patientName.value = `${profile.firstName ?? ''} ${profile.lastName ?? ''}`.trim()
      patientEmail.value = profile.email ?? ''
    }
    if (patientId.value) await Promise.all([loadDocuments(), loadTreatmentHistory()])
  } catch (error) {
    errorMessage.value = error.response?.data?.message || t.pageLoadError
  } finally {
    isLoading.value = false
  }
})
</script>
