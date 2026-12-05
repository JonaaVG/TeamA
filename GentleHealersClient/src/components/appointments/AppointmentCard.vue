<script setup>
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import nl from '@/features/appointments/nl.json'
import {
  formatDate,
  formatDateTime,
  formatRange,
} from '@/features/appointments/appointmentFormat.js'

const t = nl.appointments

const props = defineProps({
  appointment: { type: Object, required: true },
  // 'patient' | 'admin' | 'specialist'
  viewerRole: { type: String, required: true },
  // The agenda already shows the date in the day heading
  showDate: { type: Boolean, default: true },
  // Optional override when actions flags are not yet provided by the backend
  showActions: { type: Boolean, default: false },
})

const emit = defineEmits(['cancel', 'change-status'])

const isSpecialist = computed(() => props.viewerRole === 'specialist')
const isPatient = computed(() => props.viewerRole === 'patient')
const actions = computed(() => props.appointment.actions ?? {})

// Show buttons if explicitly enabled by backend flags OR via showActions fallback
const canReschedule = computed(() => Boolean(actions.value.canReschedule) || props.showActions)
const canCancel = computed(() => Boolean(actions.value.canCancel) || props.showActions)

// Visible text, e.g. "07-12-2026, 13:00 – 13:45"
const when = computed(() => {
  const a = props.appointment
  const range = formatRange(a.startTime, a.endTime)
  return props.showDate ? `${formatDate(a.startTime)}, ${range}` : range
})

// Speak times as words so the screen reader does not read digits ("13 uur 45" instead of "13:45")
function spokenTime(value) {
  const d = new Date(value)
  const h = d.getHours()
  const m = d.getMinutes()
  return m === 0 ? `${h} uur` : `${h} uur ${m}`
}

// Spoken date and time, e.g. "maandag 7 december 2026, van 13 uur tot 13 uur 45"
const spokenWhen = computed(() => {
  const a = props.appointment
  const range = `van ${spokenTime(a.startTime)} tot ${spokenTime(a.endTime)}`
  const date = new Date(a.startTime).toLocaleDateString('nl-NL', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  })
  return props.showDate ? `${date}, ${range}` : range
})

// Spoken context for the buttons, in this order: date, time, treatment, doctor/patient, location, specialty
const buttonContext = computed(() => {
  const a = props.appointment
  const treatments = (a.treatments ?? []).map((tr) => tr.name).join(', ')
  const person = isSpecialist.value
    ? `${t.card.patient}: ${a.patientName}`
    : `${t.card.doctor}: ${a.specialistName}`

  return [
    spokenWhen.value,
    treatments && `${t.card.treatment}: ${treatments}`,
    person,
    `${t.card.location}: ${a.locationName}`,
    `${t.card.specialty}: ${a.specialtyName}`,
    `${t.card.status}: ${t.status[a.status]}`
  ]
    .filter(Boolean)
    .join('. ')
})

// Accessible name of a button: starts with the visible text (so voice control keeps working),
// followed by the full appointment context
function spokenLabel(visibleText) {
  return `${visibleText}: ${buttonContext.value}`
}

// The edit button depends on the role:
// - patients move the appointment to another slot on the reschedule page (US 2.4)
// - specialists and administrative staff still point to a placeholder until their edit page exists
const editTo = computed(() =>
  isPatient.value
    ? {
      name: 'patient-appointment-reschedule',
      params: { appointmentId: props.appointment.id },
    }
    : {
      // Placeholder route for specialist and admin
      path: `/afspraken/${props.appointment.id}/wijzigen`,
      query: { rescheduleOf: props.appointment.id },
    },
)

const editText = computed(() =>
  isPatient.value ? (t.actions?.reschedule ?? 'Verzetten') : (t.actions?.edit ?? 'Wijzigen'),
)
const changeStatusText = computed(() => t.actions?.changeStatus ?? 'Status wijzigen')
const cancelText = computed(() => t.actions?.cancel ?? 'Annuleren')

const blockedMessage = computed(() => {
  const reason = props.appointment.actions?.cancelBlockedReason
  if (!reason) return ''
  const role = isSpecialist.value ? 'specialist' : 'patient'
  return t.cancelBlocked[reason]?.[role] ?? ''
})

// The specialist agenda design has no status badge; only show it there when it is notable
const showStatus = computed(
  () => !isSpecialist.value || props.appointment.status !== 'Not completed',
)

// Status is always shown as text; colour is only extra
const statusClass = computed(
  () =>
    ({
      'Not completed': 'border-blue-900 bg-white text-blue-900',
      'Completed': 'border-emerald-800 bg-emerald-50 text-emerald-900',
      'No show': 'border-amber-800 bg-amber-50 text-amber-900',
      'Cancelled': 'border-rose-800 bg-rose-50 text-rose-900',
    })[props.appointment.status] ?? 'border-slate-400 bg-white text-slate-800',
)

const extraText = (tr) =>
  t.card.extraAddedBy.replace('{name}', tr.addedByName).replace('{when}', formatDateTime(tr.addedAt))

const btn =
  'rounded-md px-4 py-2 text-center text-sm font-semibold focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700'
const btnPrimary = `${btn} inline-block bg-blue-950 text-white hover:bg-blue-900`
const btnDanger = `${btn} bg-red-900 text-white hover:bg-red-800`
const btnNeutral = `${btn} border border-slate-300 bg-white text-slate-800 hover:bg-slate-50`
</script>

<template>
  <!-- No aria-labelledby/describedby: the heading is already read once, in its own place -->
  <article class="rounded-lg border border-slate-300 bg-white p-4 text-sm text-blue-950">
    <!-- Specialists get the buttons stacked on the right, everyone else below the details -->
    <div :class="isSpecialist ? 'sm:flex sm:items-start sm:gap-4' : ''">
      <div class="grid flex-1 gap-x-6 gap-y-3 sm:grid-cols-2">
        <div class="space-y-2">
          <!-- Visible text is hidden from the screen reader, the spoken version is read instead -->
          <h3 class="font-bold">
            <span aria-hidden="true">{{ when }}</span>
            <span class="sr-only">{{ spokenWhen }}</span>
          </h3>
          <dl class="space-y-2">
            <div class="flex flex-wrap gap-x-1">
              <dt>{{ t.card.treatment }}:</dt>
              <dd class="font-semibold">
                <ul class="space-y-0.5">
                  <li v-for="tr in appointment.treatments" :key="tr.treatmentCodeId">
                    {{ tr.name }}
                    <span v-if="tr.isExtra" class="block font-normal text-slate-700">
                      {{ extraText(tr) }}
                    </span>
                  </li>
                </ul>
              </dd>
            </div>
            <div v-if="isSpecialist" class="flex flex-wrap gap-x-1">
              <dt>{{ t.card.patient }}:</dt>
              <dd class="font-semibold">{{ appointment.patientName }}</dd>
            </div>
            <div v-else class="flex flex-wrap gap-x-1">
              <dt>{{ t.card.doctor }}:</dt>
              <dd class="font-semibold">{{ appointment.specialistName }}</dd>
            </div>
          </dl>
        </div>

        <div class="flex items-start justify-between gap-3">
          <dl class="space-y-2">
            <div class="flex flex-wrap gap-x-1">
              <dt>{{ t.card.location }}:</dt>
              <dd class="font-semibold">{{ appointment.locationName }}</dd>
            </div>
            <div class="flex flex-wrap gap-x-1">
              <dt>{{ t.card.specialty }}:</dt>
              <dd class="font-semibold">{{ appointment.specialtyName }}</dd>
            </div>
          </dl>
          <span
            v-if="showStatus"
            class="ml-auto shrink-0 rounded-md border px-3 py-1.5 font-semibold"
            :class="statusClass"
          >
            <span class="sr-only">{{ t.card.status ?? 'Status' }}: </span>{{ t.status[appointment.status] }}
          </span>
        </div>
      </div>

      <div
        class="mt-4 flex flex-wrap justify-end gap-2"
        :class="isSpecialist ? 'sm:mt-0 sm:w-36 sm:flex-col sm:flex-nowrap sm:[&>*]:w-full' : ''"
      >
        <RouterLink
          v-if="canReschedule"
          :to="editTo"
          :class="btnPrimary"
          :aria-label="spokenLabel(editText)"
        >
          {{ editText }}
        </RouterLink>
        <button
          v-if="actions.canChangeStatus"
          type="button"
          :class="btnNeutral"
          :aria-label="spokenLabel(changeStatusText)"
          @click="emit('change-status', appointment)"
        >
          {{ changeStatusText }}
        </button>
        <button
          v-if="canCancel"
          type="button"
          :class="btnDanger"
          :aria-label="spokenLabel(cancelText)"
          @click="emit('cancel', appointment)"
        >
          {{ cancelText }}
        </button>
      </div>
    </div>

    <details v-if="isSpecialist && appointment.referrerNote?.trim()" class="mt-3">
      <summary class="cursor-pointer font-medium">{{ t.card.referrerNote }}</summary>
      <p class="mt-1 whitespace-pre-wrap break-words">{{ appointment.referrerNote }}</p>
    </details>

    <p v-if="blockedMessage" class="mt-3 rounded-md bg-slate-50 p-2">{{ blockedMessage }}</p>
  </article>
</template>