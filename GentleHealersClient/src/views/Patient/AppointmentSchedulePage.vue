<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'
import {
  mondayOf,
  addDays,
  toDateParam,
  weeksBetween,
} from '@/features/patients/utils/scheduleHelpers'
import ReferralSummary from '@/components/schedule/ReferralSummary.vue'
import SpecialistSelect from '@/components/schedule/SpecialistSelect.vue'
import WeekNavigator from '@/components/schedule/WeekNavigator.vue'
import DayColumn from '@/components/schedule/DayColumn.vue'

const props = defineProps({
  referralTreatmentId: {
    type: [String, Number],
    required: false,
    default: null,
  },
  patientId: {
    type: [String, Number],
    required: false,
    default: null,
  },
  previousAppointmentId: {
    type: [String, Number],
    required: false,
    default: null,
  },
})

const t = nl.schedule
const MAX_WEEKS_AHEAD = 26

const route = useRoute()
const router = useRouter()

const referralTreatmentId = computed(
  () => props.referralTreatmentId ?? route.params.referralTreatmentId ?? null
)
const patientId = computed(
  () => props.patientId ?? route.params.patientId ?? route.query.patientId ?? null
)
const previousAppointmentId = computed(
  () =>
    props.previousAppointmentId ??
    route.params.previousAppointmentId ??
    route.query.previousAppointmentId ??
    null
)

// Follow-up mode when booking a next appointment after a completed appointment
const isFollowUpMode = computed(
  () => !referralTreatmentId.value && Boolean(patientId.value || previousAppointmentId.value)
)

const context = ref(null)
const specialists = ref([])
const selectedSpecialistId = ref(null)
const treatmentCodes = ref([])
const selectedTreatmentCodeId = ref(null)
const currentMonday = mondayOf(new Date())
const weekStart = ref(currentMonday)
const days = ref([]) // [{ date, slots: [{ start, end, durationQuarters? }] | string[] }]
const selectedSlot = ref(null)

// Confirmation modal state for patient record access (AC 2.3.3)
const showPrivacyModal = ref(false)

const loadingContext = ref(true)
const loadingSchedule = ref(false)
const submitting = ref(false)
const loadError = ref('')
const scheduleError = ref('')
const submitError = ref('')
let scheduleRequest = 0

// ---------- week navigation
const weeksAhead = computed(() => weeksBetween(currentMonday, weekStart.value))
const canGoPrevious = computed(() => weeksAhead.value > 0)
const canGoNext = computed(() => weeksAhead.value < MAX_WEEKS_AHEAD)

const selectedSpecialistName = computed(
  () => specialists.value.find((s) => s.specialistId === selectedSpecialistId.value)?.fullName ?? ''
)

const followUpSummary = computed(() => {
  const ctx = context.value ?? {}
  const patientName =
    ctx.patientName ??
    ctx.patientFullName ??
    ([ctx.patientFirstName, ctx.patientLastName].filter(Boolean).join(' ') || null)

  const rawDate =
    ctx.previousAppointmentDate ??
    ctx.previousAppointmentStartTime ??
    ctx.lastAppointmentDate ??
    ctx.previousAppointment?.startTime ??
    ctx.previousAppointment?.date ??
    null

  let previousAppointmentDate = null
  if (rawDate) {
    const parsed = new Date(rawDate)
    previousAppointmentDate = Number.isNaN(parsed.getTime())
      ? String(rawDate)
      : parsed.toLocaleDateString('nl-NL', {
          day: 'numeric',
          month: 'long',
          year: 'numeric',
        })
  }

  const specialtyName =
    ctx.specialtyName ??
    ctx.specialismName ??
    ctx.departmentName ??
    ctx.specialty ??
    null

  return {
    ...ctx,
    patientName,
    previousAppointmentDate,
    specialtyName,
  }
})

const weekLabel = computed(() => {
  const first = days.value.length ? new Date(days.value[0].date) : weekStart.value
  const last = days.value.length
    ? new Date(days.value[days.value.length - 1].date)
    : addDays(weekStart.value, 6)
  const full = { day: 'numeric', month: 'long', year: 'numeric' }
  if (first.getMonth() === last.getMonth() && first.getFullYear() === last.getFullYear()) {
    return `${first.getDate()} - ${last.toLocaleDateString('nl-NL', full)}`
  }
  return `${first.toLocaleDateString('nl-NL', full)} - ${last.toLocaleDateString('nl-NL', full)}`
})

// ---------- data loading
async function loadReferralContext() {
  const id = referralTreatmentId.value
  const [contextRes, specialistsRes] = await Promise.allSettled([
    api.get(`/referral-treatments/${id}/scheduling`),
    api.get(`/referral-treatments/${id}/specialists`),
  ])

  if (contextRes.status === 'fulfilled') {
    context.value = contextRes.value.data
  }

  if (specialistsRes.status === 'fulfilled') {
    specialists.value = Array.isArray(specialistsRes.value.data)
      ? specialistsRes.value.data
      : specialistsRes.value.data?.specialists ?? []
  } else if (Array.isArray(context.value?.specialists)) {
    specialists.value = context.value.specialists
  }

  if (!context.value && !specialists.value.length) {
    throw new Error('Failed to load referral scheduling context')
  }

  treatmentCodes.value = []
  selectedTreatmentCodeId.value = null
  selectedSpecialistId.value = specialists.value[0]?.specialistId ?? null
}

async function loadFollowUpContext() {
  // Backend validates active RecordAccess and at least one completed appointment
  const { data } = await api.get('/appointments/follow-up/context', {
    params: {
      patientId: patientId.value,
      previousAppointmentId: previousAppointmentId.value,
    },
  })

  context.value = data?.context ?? data ?? null

  // Lock specialist selection to the logged-in specialist (AC 5.7.1)
  const lockedSpecialist =
    data?.specialist ??
    data?.loggedInSpecialist ??
    (Array.isArray(data?.specialists) ? data.specialists[0] : null)

  specialists.value = lockedSpecialist ? [lockedSpecialist] : []
  selectedSpecialistId.value =
    lockedSpecialist?.specialistId ??
    data?.specialistId ??
    data?.loggedInSpecialistId ??
    null

  // Load treatment codes matching the specialty of the reference appointment
  const codes = Array.isArray(data?.treatmentCodes)
    ? data.treatmentCodes
    : Array.isArray(data?.availableTreatmentCodes)
      ? data.availableTreatmentCodes
      : []

  treatmentCodes.value = codes
  selectedTreatmentCodeId.value =
    codes[0]?.treatmentCodeId ?? codes[0]?.id ?? null

  if (!context.value && !selectedSpecialistId.value) {
    throw new Error('Failed to load follow-up scheduling context')
  }
}

async function loadContext() {
  loadingContext.value = true
  loadError.value = ''
  context.value = null
  specialists.value = []
  treatmentCodes.value = []
  selectedSpecialistId.value = null
  selectedTreatmentCodeId.value = null

  try {
    if (referralTreatmentId.value) {
      await loadReferralContext()
    } else if (isFollowUpMode.value) {
      await loadFollowUpContext()
    } else {
      throw new Error('Missing referralTreatmentId or follow-up parameters')
    }
  } catch (err) {
    loadError.value = err?.response?.data?.message || t.loadError
  } finally {
    loadingContext.value = false
  }
}

async function loadSlots() {
  if (!selectedSpecialistId.value) {
    days.value = []
    return
  }

  // Ignore responses of outdated requests (fast week/specialist switching)
  const request = ++scheduleRequest
  loadingSchedule.value = true
  scheduleError.value = ''

  try {
    const url = isFollowUpMode.value
      ? '/appointments/follow-up/availability'
      : `/referral-treatments/${referralTreatmentId.value}/availability`

    const params = {
      specialistId: selectedSpecialistId.value,
      weekStart: toDateParam(weekStart.value),
      ...(isFollowUpMode.value
        ? {
            patientId: patientId.value ?? context.value?.patientId,
            previousAppointmentId:
              previousAppointmentId.value ?? context.value?.previousAppointmentId,
            treatmentCodeId: selectedTreatmentCodeId.value ?? undefined,
          }
        : {}),
    }

    const { data } = await api.get(url, { params })
    if (request !== scheduleRequest) return
    days.value = Array.isArray(data?.days) ? data.days : []
  } catch {
    if (request !== scheduleRequest) return
    days.value = []
    scheduleError.value = t.scheduleError
  } finally {
    if (request === scheduleRequest) {
      loadingSchedule.value = false
    }
  }
}

// ---------- actions
function changeWeek(offset) {
  const nextWeek = addDays(weekStart.value, offset * 7)
  const nextWeeksAhead = weeksBetween(currentMonday, nextWeek)
  if (nextWeeksAhead < 0 || nextWeeksAhead > MAX_WEEKS_AHEAD) return
  weekStart.value = nextWeek
}

function selectSlot(slot) {
  selectedSlot.value = slot
  submitError.value = ''
}

function cancel() {
  router.back()
}

function extractSlotStart(slot) {
  if (!slot) return null
  if (typeof slot === 'string') return slot
  return slot.start ?? slot.startTime ?? null
}

function closePrivacyModal() {
  if (submitting.value) return
  showPrivacyModal.value = false
}

async function submitFollowUpAppointment(startTime) {
  await api.post('/appointments/follow-up', {
    patientId: Number(patientId.value ?? context.value?.patientId),
    previousAppointmentId: Number(
      previousAppointmentId.value ?? context.value?.previousAppointmentId
    ),
    treatmentCodeId: selectedTreatmentCodeId.value,
    startTime,
  })
}

async function submitPatientAppointment(startTime) {
  await api.post(`/referral-treatments/${referralTreatmentId.value}/appointments`, {
    specialistId: selectedSpecialistId.value,
    startTime,
    acceptsRecordAccess: true,
  })
}

async function executeBooking(acceptsRecordAccess = false) {
  if (!selectedSlot.value || !selectedSpecialistId.value || submitting.value) return
  if (!isFollowUpMode.value && !acceptsRecordAccess) return

  submitting.value = true
  submitError.value = ''

  const startTime = extractSlotStart(selectedSlot.value)

  try {
    if (isFollowUpMode.value) {
      await submitFollowUpAppointment(startTime)
    } else {
      await submitPatientAppointment(startTime)
    }

    showPrivacyModal.value = false
    router.back()
  } catch (err) {
    showPrivacyModal.value = false
    submitError.value =
      err?.response?.data?.message || t.scheduleError || 'Inplannen is niet gelukt.'
  } finally {
    submitting.value = false
  }
}

function planAppointment() {
  if (!selectedSlot.value || !selectedSpecialistId.value || submitting.value) return
  if (isFollowUpMode.value && treatmentCodes.value.length > 0 && !selectedTreatmentCodeId.value) {
    submitError.value = 'Kies eerst een zorgcode voor de vervolgafspraak.'
    return
  }

  submitError.value = ''

  // Patient referral booking requires explicit privacy confirmation before POST (AC 2.3.3)
  if (!isFollowUpMode.value) {
    showPrivacyModal.value = true
    return
  }

  executeBooking(false)
}

watch(selectedSpecialistId, () => {
  selectedSlot.value = null
  days.value = []
  loadSlots()
})

watch(selectedTreatmentCodeId, () => {
  if (!isFollowUpMode.value) return
  selectedSlot.value = null
  loadSlots()
})

watch(weekStart, () => {
  selectedSlot.value = null
  loadSlots()
})

watch([referralTreatmentId, patientId, previousAppointmentId], () => {
  loadContext()
})

onMounted(loadContext)
</script>

<template>
  <main class="min-h-screen bg-[#eaf3fc] px-4 py-6 text-[#12356b] sm:px-8">
    <div class="mx-auto max-w-5xl">
      <h1 class="text-2xl font-bold">{{ t.title }}</h1>
      <p class="mt-1 text-sm">{{ t.subtitle }}</p>

      <p v-if="loadingContext" role="status" class="mt-6 text-sm">{{ t.loading }}</p>
      <p
        v-else-if="loadError"
        role="alert"
        class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
      >
        {{ loadError }}
      </p>

      <template v-else-if="context || specialists.length">
        <ReferralSummary
          v-if="context"
          :context="isFollowUpMode ? followUpSummary : context"
          :mode="isFollowUpMode ? 'follow-up' : 'referral'"
          :patient-name="isFollowUpMode ? followUpSummary.patientName : undefined"
          :previous-appointment-date="
            isFollowUpMode ? followUpSummary.previousAppointmentDate : undefined
          "
          :specialty-name="isFollowUpMode ? followUpSummary.specialtyName : undefined"
        />

        <!-- In follow-up mode, specialist is fixed to the logged-in specialist -->
        <div
          v-if="isFollowUpMode"
          class="mt-6 rounded-lg border border-slate-200 bg-white p-4"
        >
          <p class="text-xs font-semibold uppercase tracking-wide text-slate-500">
            Behandelend specialist
          </p>
          <p class="mt-1 font-semibold text-[#12356b]">
            {{ selectedSpecialistName || context?.specialistName || 'Ingelogde specialist' }}
          </p>

          <div v-if="treatmentCodes.length" class="mt-4">
            <label for="follow-up-treatment-code" class="block text-sm font-medium">
              Zorgcode (zelfde specialisme)
            </label>
            <select
              id="follow-up-treatment-code"
              v-model="selectedTreatmentCodeId"
              class="mt-1.5 w-full rounded-md border border-slate-300 bg-white px-3 py-2 text-sm text-[#12356b] focus:border-[#12356b] focus:outline-none focus:ring-2 focus:ring-[#12356b]"
            >
              <option
                v-for="code in treatmentCodes"
                :key="code.treatmentCodeId ?? code.id"
                :value="code.treatmentCodeId ?? code.id"
              >
                {{ code.code ? `${code.code} - ` : '' }}{{ code.description ?? code.name }}
                {{ code.durationQuarters ? `(${code.durationQuarters * 15} min)` : '' }}
              </option>
            </select>
          </div>
        </div>

        <SpecialistSelect
          v-else
          v-model="selectedSpecialistId"
          :specialists="specialists"
        />

        <!-- Week schedule -->
        <section v-if="selectedSpecialistId" class="mt-6">
          <h3 class="text-sm">{{ t.availableTimes.replace('{name}', selectedSpecialistName) }}</h3>

          <WeekNavigator
            :week-label="weekLabel"
            :can-go-previous="canGoPrevious"
            :can-go-next="canGoNext"
            :disabled="loadingSchedule || submitting"
            @change="changeWeek"
          />

          <p
            v-if="scheduleError"
            role="alert"
            class="mt-4 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
          >
            {{ scheduleError }}
          </p>
          <p v-else-if="loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.loading }}
          </p>
          <p v-else-if="!loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.closedWeek }}
          </p>

          <!-- One column per open day -->
          <div
            v-else
            :aria-busy="loadingSchedule"
            class="mt-4 grid grid-cols-[repeat(auto-fit,minmax(9rem,1fr))] gap-3 transition-opacity"
            :class="{ 'opacity-60': loadingSchedule }"
          >
            <DayColumn
              v-for="day in days"
              :key="day.date"
              :day="day"
              :selected-slot="selectedSlot"
              @select="selectSlot"
            />
          </div>
        </section>

        <p
          v-if="submitError"
          role="alert"
          class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
        >
          {{ submitError }}
        </p>

        <!-- Actions -->
        <div class="mt-10 grid grid-cols-1 gap-3 sm:grid-cols-[1fr_2fr]">
          <button
            type="button"
            :disabled="submitting"
            class="rounded-md border border-slate-400 bg-white px-4 py-2.5 text-lg font-bold hover:bg-[#eaf3fc] disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
            @click="cancel"
          >
            {{ t.cancel }}
          </button>
          <button
            type="button"
            :disabled="!selectedSlot || submitting"
            class="rounded-md bg-[#12356b] px-4 py-2.5 text-lg font-bold text-white enabled:hover:bg-[#0d2a56] disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-2"
            @click="planAppointment"
          >
            {{ t.plan }}
          </button>
        </div>
      </template>
    </div>

    <!-- Confirmation modal for record access (AC 2.3.3) -->
    <div
      v-if="showPrivacyModal"
      role="dialog"
      aria-modal="true"
      aria-labelledby="privacy-modal-title"
      class="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/60 p-4"
      @keydown.esc="closePrivacyModal"
    >
      <div class="w-full max-w-lg rounded-xl border border-slate-200 bg-white p-6 shadow-xl">
        <h2 id="privacy-modal-title" class="text-xl font-bold text-[#12356b]">
          Toestemming inzage medisch dossier
        </h2>
        <p class="mt-3 text-sm leading-relaxed text-slate-700">
          Om deze afspraak definitief in te plannen bij
          <strong>{{ selectedSpecialistName || 'de geselecteerde specialist' }}</strong>
          geeft u toestemming dat de specialist uw relevante medische gegevens en
          verwijsinformatie mag inzien ten behoeve van uw behandeling.
        </p>
        <p class="mt-2 text-xs text-slate-600">
          Zonder deze bevestiging wordt de afspraak niet vastgelegd.
        </p>

        <div class="mt-6 flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
          <button
            type="button"
            :disabled="submitting"
            class="rounded-md border border-slate-300 bg-white px-4 py-2 text-sm font-semibold text-[#12356b] hover:bg-slate-50 disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
            @click="closePrivacyModal"
          >
            Annuleren
          </button>
          <button
            type="button"
            :disabled="submitting"
            class="rounded-md bg-[#12356b] px-4 py-2 text-sm font-semibold text-white hover:bg-[#0d2a56] disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-2"
            @click="executeBooking(true)"
          >
            {{ submitting ? 'Bezig met inplannen...' : 'Akkoord en afspraak inplannen' }}
          </button>
        </div>
      </div>
    </div>
  </main>
</template>