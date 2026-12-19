<template>
  <main class="min-h-screen bg-blue-50/70 p-4 sm:p-6">
    <div class="mx-auto max-w-4xl">
      <h1 v-if="isLoading || errorMessage" id="page-title" tabindex="-1" class="sr-only">{{ t.itemLabel }}</h1>
      <p v-if="document" ref="documentAnnouncement" tabindex="-1" class="sr-only">
        {{ t.itemTypes[document.type] }}: {{ document.title }}. {{ t.documentDateLabel }}: {{ formatDate(document.createdAt) }}.
        {{ t.documentAuthorLabel }}: {{ document.authorName }} ({{ document.authorRole }}).
        {{ t.noteHeading }}: {{ document.content || t.noNote }}.
        {{ t.attachment }}: {{ document.fileName || t.noAttachment }}.
      </p>
      <p v-if="isLoading" role="status" class="text-sm text-slate-600">{{ t.documentLoading }}</p>
      <p v-else-if="errorMessage" role="alert" class="rounded-lg border border-red-700 bg-red-50 p-3 text-sm font-medium text-red-900">
        {{ errorMessage }}
      </p>

      <article v-else-if="document" class="rounded-xl border border-slate-300 bg-white p-5 shadow-xs sm:p-6">
        <p class="mb-2 text-xs font-semibold text-slate-600">{{ t.itemTypes[document.type] }}</p>
        <h1 id="page-title" tabindex="-1" class="break-words text-2xl font-bold text-blue-950 [overflow-wrap:anywhere]">{{ document.title }}</h1>
        <p class="mt-2 text-sm text-slate-600">
          <span class="sr-only">{{ t.documentDateLabel }}: </span>{{ formatDate(document.createdAt) }}
        </p>
        <p class="mt-1 text-sm text-slate-600 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950" tabindex="0">
          <span class="sr-only">{{ t.documentAuthorLabel }}: </span>{{ document.authorName }} ({{ document.authorRole }})
        </p>

        <section v-if="document.content" aria-labelledby="note-heading" class="mt-5 min-w-0 rounded-lg border border-slate-200 bg-slate-50 p-4">
          <h2 id="note-heading" class="mb-2 font-bold text-blue-950">{{ t.noteHeading }}</h2>
          <p class="whitespace-pre-wrap text-sm leading-6 text-slate-800 [overflow-wrap:anywhere] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950" tabindex="0">{{ document.content }}</p>
        </section>

        <section aria-labelledby="attachment-heading" class="mt-5 rounded-lg bg-blue-50 p-4">
          <h2 id="attachment-heading" class="mb-2 font-bold text-blue-950">{{ t.attachment }}</h2>
          <p v-if="!document.fileName" class="text-sm text-slate-600 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950" tabindex="0">{{ t.noAttachment }}</p>
          <p v-else-if="fileLoading" role="status" class="text-sm text-slate-600">{{ t.attachmentLoading }}</p>
          <p v-else-if="fileError" role="alert" class="text-sm font-medium text-red-800">{{ fileError }}</p>
          <div v-else class="flex flex-wrap gap-x-5 gap-y-2 text-sm">
            <a :href="fileUrl" target="_blank" rel="noopener noreferrer" class="font-semibold text-blue-900 underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950">
              <span class="sr-only">{{ t.attachment }}: </span>
              {{ document.fileName }}
              <span class="sr-only">({{ t.openInNewTab }})</span>
            </a>
          </div>
        </section>
      </article>

      <button type="button" class="mt-5 rounded-lg border border-blue-800 bg-white px-4 py-2 text-sm font-bold text-blue-950 hover:bg-blue-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950" @click="goBack">
        {{ t.backToRecord }}
      </button>
    </div>
  </main>
</template>

<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { parseJwt } from '@/services/JwtParser.js'
import { getPatientRecordItems, getPatientDocumentContent } from '@/services/patientDocuments'
import nl from '@/features/patients/nl.json'

const props = defineProps({
  patientId: { type: Number, required: true },
  recordItemId: { type: Number, required: true },
})
const router = useRouter()
const t = nl.record
const userRole = parseJwt(localStorage.getItem('token'))?.role
const document = ref(null)
const documentAnnouncement = ref(null)
const fileUrl = ref('')
const fileLoading = ref(false)
const fileError = ref('')
const errorMessage = ref('')
const isLoading = ref(true)
const formatDate = (value) => new Date(value).toLocaleDateString('nl-NL')
const goBack = () => userRole === 'Patient'
  ? router.push({ name: 'patient-own-medical-record' })
  : router.push({ name: 'patient-record', params: { patientId: props.patientId } })

onMounted(async () => {
  try {
    const documents = await getPatientRecordItems(props.patientId)
    document.value = documents.find((item) => item.recordItemId === props.recordItemId) ?? null
    if (!document.value) {
      errorMessage.value = t.documentNotFound
      return
    }

    if (document.value.fileName) {
      fileLoading.value = true
      try {
        const file = await getPatientDocumentContent(props.patientId, props.recordItemId)
        fileUrl.value = URL.createObjectURL(file)
      } catch (error) {
        fileError.value = error.response?.data?.message || t.documentOpenError
      } finally {
        fileLoading.value = false
      }
    }
  } catch (error) {
    errorMessage.value = error.response?.status === 403
      ? t.noPatientAccess
      : error.response?.data?.message || t.documentsLoadError
  } finally {
    isLoading.value = false
    await nextTick()
    if (document.value) {
      documentAnnouncement.value?.focus()
    } else {
      document.getElementById('page-title')?.focus()
    }
  }
})

onBeforeUnmount(() => {
  if (fileUrl.value) URL.revokeObjectURL(fileUrl.value)
})
</script>
