<script setup>
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'
import { useToast } from '@/features/shared/useToast.js'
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
const { showToast } = useToast()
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
const privacyDialogRef = ref(null)
let lastFocusedElement = null

// Text announced by the polite live region (screen readers)
const liveMessage = ref('')

const loadingContext = ref(true)
const loadingSchedule = ref(false)
const submitting = ref(false)
const loadError = ref('')
const scheduleError = ref('')
const submitError = ref('')
let scheduleRequest = 0

// ---------- helpers
// Replaces {placeholders} in a nl.json template
function fill(template, values) {
  return Object.entries(values).reduce(
    (text, [key, value]) => text.replaceAll(`{${key}}`, value ?? ''),
    template
  )
}

// Updates the live region; clearing first makes sure identical messages are announced again
function announce(message) {
  liveMessage.value = ''
  nextTick(() => {
    liveMessage.value = message
  })
}

function extractSlotStart(slot) {
  if (!slot) return null
  if (typeof slot === 'string') return slot
  return slot.start ?? slot.startTime ?? null
}

function treatmentCodeLabel(code) {
  const prefix = code.code ? `${code.code} - ` : ''
  const description = code.description ?? code.name ?? ''
  const duration = code.durationQuarters
    ? ` (${fill(nl.referral.durationUnit, { minutes: code.durationQuarters * 15 })})`
    : ''
  return `${prefix}${description}${duration}`
}

// ---------- week navigation
const weeksAhead = computed(() => weeksBetween(currentMonday, weekStart.value))
const canGoPrevious = computed(() => weeksAhead.value > 0)
const canGoNext = computed(() => weeksAhead.value < MAX_WEEKS_AHEAD)

const selectedSpecialistName = computed(
  () =>
    specialists.value.find((s) => String(s.specialistId) === String(selectedSpecialistId.value))?.fullName ?? ''
)

// Name used in screen reader texts, also valid in follow-up mode
const specialistDisplayName = computed(
  () =>
    selectedSpecialistName.value ||
    context.value?.specialistName ||
    t.followUp.fallbackSpecialist
)

// Readable day and time of the selected slot, for example "dinsdag 8 december 2026" and "10:00"
const selectedSlotParts = computed(() => {
  const start = extractSlotStart(selectedSlot.value)
  if (!start) return null
  const date = new Date(start)
  if (Number.isNaN(date.getTime())) return null
  return {
    day: date.toLocaleDateString('nl-NL', {
      weekday: 'long',
      day: 'numeric',
      month: 'long',
      year: 'numeric',
    }),
    time: date.toLocaleTimeString('nl-NL', { hour: '2-digit', minute: '2-digit' }),
  }
})

const selectedSlotSummary = computed(() =>
  selectedSlotParts.value
    ? fill(t.selectedSummary, {
      ...selectedSlotParts.value,
      name: specialistDisplayName.value,
    })
    : ''
)

// The plan button reads the whole line (action, day, time and specialist) when it gets focus
const planButtonLabel = computed(() => {
  if (submitting.value) return t.planBusyLabel
  if (!selectedSlot.value) return t.planNoSlotLabel
  if (!selectedSlotParts.value) return t.plan
  return fill(t.planSelectedLabel, {
    ...selectedSlotParts.value,
    name: specialistDisplayName.value,
  })
})

// aria-disabled keeps the button focusable so screen reader users hear why it is not available yet
const isPlanDisabled = computed(() => !selectedSlot.value || submitting.value)

const privacyConfirmLabel = computed(() =>
  selectedSlotParts.value
    ? fill(t.privacyModal.confirmLabel, {
      ...selectedSlotParts.value,
      name: specialistDisplayName.value,
    })
    : t.privacyModal.confirm
)

const privacyAppointmentText = computed(() =>
  selectedSlotParts.value ? fill(t.privacyModal.appointment, selectedSlotParts.value) : ''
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

    if (data?.calendarUnavailable) {
      days.value = []
      scheduleError.value = t.calendarUnavailable
      return
    }

    // Tell screen reader users which week is now shown (the closed week text is a status itself)
    if (days.value.length) {
      announce(fill(t.weekLoaded, { week: weekLabel.value }))
    }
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

// ---------- privacy modal (focus management for screen readers and keyboard users)
async function openPrivacyModal() {
  lastFocusedElement = document.activeElement
  showPrivacyModal.value = true
  await nextTick()
  // Focus the dialog itself so the title and description are read first
  privacyDialogRef.value?.focus()
}

function hidePrivacyModal() {
  showPrivacyModal.value = false
  // Give focus back to the element that opened the dialog
  nextTick(() => lastFocusedElement?.focus?.())
}

function closePrivacyModal() {
  if (submitting.value) return
  hidePrivacyModal()
}

function onPrivacyKeydown(event) {
  if (event.key === 'Escape') {
    event.stopPropagation()
    closePrivacyModal()
    return
  }

  if (event.key !== 'Tab') return

  // Keep Tab and Shift+Tab inside the dialog
  const focusable = privacyDialogRef.value?.querySelectorAll(
    'button:not([disabled]), [href], select, input, textarea, [tabindex]:not([tabindex="-1"])'
  )
  if (!focusable?.length) {
    event.preventDefault()
    return
  }

  const first = focusable[0]
  const last = focusable[focusable.length - 1]
  const active = document.activeElement

  if (event.shiftKey && (active === first || active === privacyDialogRef.value)) {
    event.preventDefault()
    last.focus()
  } else if (!event.shiftKey && active === last) {
    event.preventDefault()
    first.focus()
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

  if (selectedSlotParts.value) {
    announce(fill(t.slotSelectedAnnouncement, selectedSlotParts.value))
  }
}

function cancel() {
  router.back()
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
  try {
    const { data } = await api.post(`/referral-treatments/${referralTreatmentId.value}/appointments`, {
      specialistId: selectedSpecialistId.value,
      startTime,
      acceptsRecordAccess: true,
    })
    // showToast must render inside a role="status" element so screen readers announce it
    if (data.emailSent) {
      showToast(t.success, 'success')
    } else {
      showToast(t.successEmailFailed, 'warning')
    }
    await router.push({ name: 'referral-overview' })
  } catch (err) {
    if (err?.response?.status === 403) {
      throw new Error(t.privacyError)
    }
    throw err
  }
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
      hidePrivacyModal()
      router.back()
    } else {
      // The patient flow already navigates to the referral overview itself
      await submitPatientAppointment(startTime)
      showPrivacyModal.value = false
    }
  } catch (err) {
    hidePrivacyModal()
    submitError.value =
      err?.response?.data?.message || err?.message || t.scheduleError || nl.errors.Unknown
  } finally {
    submitting.value = false
  }
}

function planAppointment() {
  if (submitting.value) return

  // The button stays focusable when disabled, so explain what is missing
  if (!selectedSlot.value || !selectedSpecialistId.value) {
    submitError.value = t.noSlotSelected
    return
  }

  if (isFollowUpMode.value && treatmentCodes.value.length > 0 && !selectedTreatmentCodeId.value) {
    submitError.value = t.followUp.chooseTreatmentCode
    return
  }

  submitError.value = ''

  // Patient referral booking requires explicit privacy confirmation before POST (AC 2.3.3)
  if (!isFollowUpMode.value) {
    openPrivacyModal()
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
    <!-- Polite live region for selection and week changes -->
    <div class="sr-only" role="status" aria-live="polite" aria-atomic="true">{{ liveMessage }}</div>

    <div class="mx-auto max-w-5xl">
      <h1 class="text-2xl font-bold" id="page-title" tabindex="-1">{{ t.title }}</h1>
      <p class="mt-1 text-sm">{{ t.subtitle }}</p>

      <p v-if="loadingContext" role="status" class="mt-6 text-sm">{{ t.loading }}</p>
      <p v-else-if="loadError" role="alert"
        class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800">
        {{ loadError }}
      </p>

      <template v-else-if="context || specialists.length">
        <ReferralSummary v-if="context" :context="isFollowUpMode ? followUpSummary : context"
          :mode="isFollowUpMode ? 'follow-up' : 'referral'"
          :patient-name="isFollowUpMode ? followUpSummary.patientName : undefined" :previous-appointment-date="isFollowUpMode ? followUpSummary.previousAppointmentDate : undefined
            " :specialty-name="isFollowUpMode ? followUpSummary.specialtyName : undefined" />

        <!-- In follow-up mode, specialist is fixed to the logged-in specialist -->
        <div v-if="isFollowUpMode" class="mt-6 rounded-lg border border-slate-200 bg-white p-4">
          <p class="text-xs font-semibold uppercase tracking-wide text-slate-500">
            {{ t.followUp.specialistHeading }}
          </p>
          <p class="mt-1 font-semibold text-[#12356b]">
            {{ specialistDisplayName }}
          </p>

          <div v-if="treatmentCodes.length" class="mt-4">
            <label for="follow-up-treatment-code" class="block text-sm font-medium">
              {{ t.followUp.treatmentCodeLabel }}
            </label>
            <select id="follow-up-treatment-code" v-model="selectedTreatmentCodeId"
              class="mt-1.5 w-full rounded-md border border-slate-300 bg-white px-3 py-2 text-sm text-[#12356b] focus:border-[#12356b] focus:outline-none focus:ring-2 focus:ring-[#12356b]">
              <option v-for="code in treatmentCodes" :key="code.treatmentCodeId ?? code.id"
                :value="code.treatmentCodeId ?? code.id">
                {{ treatmentCodeLabel(code) }}
              </option>
            </select>
          </div>
        </div>

        <SpecialistSelect v-else v-model="selectedSpecialistId" :specialists="specialists" />

        <!-- Week schedule -->
        <section v-if="selectedSpecialistId" class="mt-6" aria-labelledby="schedule-heading">
          <h2 id="schedule-heading" class="text-sm">
            {{ t.availableTimes.replace('{name}', selectedSpecialistName) }}
          </h2>

          <WeekNavigator :week-label="weekLabel" :can-go-previous="canGoPrevious" :can-go-next="canGoNext"
            :disabled="loadingSchedule || submitting" @change="changeWeek" />

          <p v-if="scheduleError" role="alert"
            class="mt-4 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800">
            {{ scheduleError }}
          </p>
          <p v-else-if="loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.loading }}
          </p>
          <p v-else-if="!loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.closedWeek }}
          </p>

          <!-- One column per open day -->
          <div v-else :aria-busy="loadingSchedule"
            class="mt-4 grid grid-cols-[repeat(auto-fit,minmax(9rem,1fr))] gap-3 transition-opacity"
            :class="{ 'opacity-60': loadingSchedule }">
            <DayColumn v-for="day in days" :key="day.date" :day="day" :selected-slot="selectedSlot"
              @select="selectSlot" />
          </div>
        </section>

        <!-- Visible summary of the chosen slot (not live, the live region announces the selection) -->
        <p v-if="selectedSlotSummary" class="mt-6 text-sm font-semibold">
          {{ selectedSlotSummary }}
        </p>

        <p v-if="submitError" role="alert"
          class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800">
          {{ submitError }}
        </p>

        <!-- Actions -->
        <div class="mt-10 grid grid-cols-1 gap-3 sm:grid-cols-[1fr_2fr]">
          <button type="button" :disabled="submitting" :aria-label="t.cancelLabel"
            class="rounded-md border border-slate-400 bg-white px-4 py-2.5 text-lg font-bold hover:bg-[#eaf3fc] disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
            @click="cancel">
            {{ t.cancel }}
          </button>
          <button type="button" :aria-disabled="isPlanDisabled" :aria-label="planButtonLabel"
            class="rounded-md bg-[#12356b] px-4 py-2.5 text-lg font-bold text-white hover:bg-[#0d2a56] aria-disabled:cursor-not-allowed aria-disabled:opacity-40 aria-disabled:hover:bg-[#12356b] focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-2"
            @click="planAppointment">
            {{ submitting ? t.planBusy : t.plan }}
          </button>
        </div>
      </template>
    </div>

    <!-- Confirmation modal for record access (AC 2.3.3) -->
    <div v-if="showPrivacyModal" class="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/60 p-4">
      <div ref="privacyDialogRef" role="dialog" aria-modal="true" tabindex="-1"
        aria-labelledby="privacy-modal-title"
        aria-describedby="privacy-modal-text privacy-modal-appointment privacy-modal-note"
        class="w-full max-w-lg rounded-xl border border-slate-200 bg-white p-6 shadow-xl focus:outline-none"
        @keydown="onPrivacyKeydown">
        <h2 id="privacy-modal-title" class="text-xl font-bold text-[#12356b]">
          {{ t.privacyModal.title }}
        </h2>
        <p id="privacy-modal-text" class="mt-3 text-sm leading-relaxed text-slate-700">
          {{ t.privacyModal.textBefore }}
          <strong>{{ selectedSpecialistName || t.privacyModal.fallbackSpecialist }}</strong>
          {{ t.privacyModal.textAfter }}
        </p>
        <p id="privacy-modal-appointment" class="mt-2 text-sm font-semibold text-slate-700">
          {{ privacyAppointmentText }}
        </p>
        <p id="privacy-modal-note" class="mt-2 text-xs text-slate-600">
          {{ t.privacyModal.note }}
        </p>

        <div class="mt-6 flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
          <button type="button" :disabled="submitting" :aria-label="t.privacyModal.cancelLabel"
            class="rounded-md border border-slate-300 bg-white px-4 py-2 text-sm font-semibold text-[#12356b] hover:bg-slate-50 disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
            @click="closePrivacyModal">
            {{ t.privacyModal.cancel }}
          </button>
          <button type="button" :disabled="submitting" :aria-label="privacyConfirmLabel"
            class="rounded-md bg-[#12356b] px-4 py-2 text-sm font-semibold text-white hover:bg-[#0d2a56] disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-2"
            @click="executeBooking(true)">
            {{ submitting ? t.privacyModal.confirmBusy : t.privacyModal.confirm }}
          </button>
        </div>
      </div>
    </div>
  </main>
</template>
