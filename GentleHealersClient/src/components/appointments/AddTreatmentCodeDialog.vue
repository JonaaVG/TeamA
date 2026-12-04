<script setup>
import { computed, ref, watch } from 'vue'
import api from '@/services/api'
import nl from '@/features/appointments/nl.json'
import { formatDate, formatRange } from '@/features/appointments/appointmentFormat.js'

const t = nl.appointments.addCodeDialog

const props = defineProps({
  appointment: { type: Object, default: null },
  busy: { type: Boolean, default: false },
  error: { type: String, default: '' },
})
const emit = defineEmits(['confirm', 'close'])

const dialog = ref(null)
const treatmentCodes = ref([])
const specialties = ref([])
const selectedSpecialtyId = ref('')
const treatmentCodeId = ref('')
const loadError = ref('')
let loaded = false

// Options are fetched the first time the dialog opens and reused afterwards
async function loadOptions() {
  if (loaded) return
  loadError.value = ''
  try {
    const [codesRes, specialtiesRes] = await Promise.all([
      api.get('/treatment-codes/active'),
      api.get('/specialties'),
    ])
    treatmentCodes.value = codesRes.data
    specialties.value = specialtiesRes.data
    loaded = true
  } catch (err) {
    loadError.value = err.response?.data?.message || t.loadError
  }
}

watch(
  () => props.appointment,
  (appointment) => {
    if (appointment) {
      selectedSpecialtyId.value = ''
      treatmentCodeId.value = ''
      dialog.value?.showModal()
      loadOptions()
    } else {
      dialog.value?.close()
    }
  },
  { flush: 'post' },
)

// All active codes are allowed (any specialty); codes already on the appointment are hidden
const availableCodes = computed(() => {
  const used = new Set((props.appointment?.treatments ?? []).map((tr) => tr.treatmentCodeId))
  return treatmentCodes.value.filter(
    (c) =>
      !used.has(c.treatmentCodeId) &&
      (selectedSpecialtyId.value === '' || c.specialtyId === selectedSpecialtyId.value),
  )
})

// Clear the chosen code when the filter hides it
watch(selectedSpecialtyId, () => {
  if (!availableCodes.value.some((c) => c.treatmentCodeId === treatmentCodeId.value)) {
    treatmentCodeId.value = ''
  }
})
</script>

<template>
  <dialog
    ref="dialog"
    class="m-auto w-full max-w-md rounded-lg p-0 backdrop:bg-slate-900/50"
    aria-labelledby="add-code-dialog-title"
    @close="emit('close')"
  >
    <form
      v-if="appointment"
      class="flex flex-col gap-3 p-6"
      @submit.prevent="emit('confirm', { treatmentCodeId })"
    >
      <h2 id="add-code-dialog-title" class="text-lg font-semibold text-blue-950">
        {{ t.title }}
      </h2>
      <p class="text-sm text-slate-700">
        {{ formatDate(appointment.startTime) }},
        {{ formatRange(appointment.startTime, appointment.endTime) }}
      </p>
      <p class="rounded-md bg-slate-50 p-2 text-sm text-slate-700">{{ t.unchangedNote }}</p>

      <div>
        <label for="add-code-specialty" class="mb-1 block text-sm text-slate-800">
          {{ t.specialtyLabel }}
        </label>
        <select
          id="add-code-specialty"
          v-model="selectedSpecialtyId"
          class="w-full rounded-lg border border-slate-400 bg-white px-3 py-2.5 text-sm text-slate-800 focus:border-blue-950 focus:outline-none focus:ring-1 focus:ring-blue-950"
        >
          <option value="">{{ t.allSpecialties }}</option>
          <option v-for="s in specialties" :key="s.specialtyId" :value="s.specialtyId">
            {{ s.name }}
          </option>
        </select>
      </div>

      <div>
        <label for="add-code-code" class="mb-1 block text-sm text-slate-800">
          {{ t.codeLabel }}
        </label>
        <select
          id="add-code-code"
          v-model="treatmentCodeId"
          required
          :disabled="!availableCodes.length"
          class="w-full rounded-lg border border-slate-400 bg-white px-3 py-2.5 text-sm text-slate-800 focus:border-blue-950 focus:outline-none focus:ring-1 focus:ring-blue-950 disabled:bg-slate-100"
        >
          <option value="" disabled>{{ t.codePlaceholder }}</option>
          <option v-for="code in availableCodes" :key="code.treatmentCodeId" :value="code.treatmentCodeId">
            {{ code.careCode }} – {{ code.description }}
          </option>
        </select>
        <p v-if="loaded && !availableCodes.length" class="mt-1 text-sm text-slate-600">
          {{ t.noCodes }}
        </p>
      </div>

      <p v-if="loadError || error" role="alert" class="rounded-md bg-rose-50 p-2 text-sm text-rose-900">
        {{ loadError || error }}
      </p>

      <div class="flex justify-end gap-2">
        <button
          type="button"
          class="rounded-md border border-slate-300 px-3 py-1.5 text-sm font-medium text-slate-800 hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950"
          @click="emit('close')"
        >
          {{ t.close }}
        </button>
        <button
          type="submit"
          :disabled="busy || !treatmentCodeId"
          class="rounded-md bg-blue-950 px-3 py-1.5 text-sm font-medium text-white hover:bg-blue-900 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950 disabled:opacity-60"
        >
          {{ t.confirm }}
        </button>
      </div>
    </form>
  </dialog>
</template>