<script setup>
import { computed, ref, watch } from 'vue'
import api from '@/services/api'
import nl from '@/features/appointments/nl.json'
import { formatDialogDate, formatRange } from '@/features/appointments/appointmentFormat.js'

const t = nl.appointments.cancelDialog
const c = nl.appointments.card

const props = defineProps({
  appointment: { type: Object, default: null },
  // 'patient' | 'admin' | 'specialist'
  viewerRole: { type: String, required: true },
  // Only used for admin and specialist, where the parent still performs the cancellation
  busy: { type: Boolean, default: false },
  error: { type: String, default: '' },
})

// 'cancelled' is emitted after a successful patient cancellation (US 2.4)
// 'confirm' is kept for the other roles, so their flow does not change
const emit = defineEmits(['confirm', 'cancelled', 'close'])

const dialog = ref(null)
const revokeAccess = ref(false)
const localBusy = ref(false)
const localError = ref('')

const isPatient = computed(() => props.viewerRole === 'patient')
const isBusy = computed(() => localBusy.value || props.busy)
const shownError = computed(() => localError.value || props.error)

// Native <dialog> gives focus trapping, Escape and aria-modal for free.
// It also returns focus to the button that opened it when it closes.
watch(
  () => props.appointment,
  (appointment) => {
    if (appointment) {
      revokeAccess.value = false
      localError.value = ''
      dialog.value?.showModal()
    } else {
      dialog.value?.close()
    }
  },
  { flush: 'post' },
)

const treatmentNames = (a) => (a.treatments ?? []).map((tr) => tr.name).join(', ')

async function cancelAsPatient() {
  if (localBusy.value || !props.appointment) return

  localBusy.value = true
  localError.value = ''

  try {
    // The server decides whether access is revoked: automatically, by choice, or not at all (AC 2.4.4)
    const { data } = await api.post(`/appointments/${props.appointment.id}/cancel-own`, {
      revokeAccess: Boolean(revokeAccess.value),
    })
    emit('cancelled', { appointment: props.appointment, ...data })
    // Close native dialog immediately after successful cancellation
    dialog.value?.close()
  } catch (err) {
    const code = err?.response?.data?.code
    localError.value =
      (code && t.cancelErrors?.[code]?.replace('{hours}', err?.response?.data?.noticeHours ?? '')) ||
      err?.response?.data?.message ||
      t.cancelErrors.Unknown
  } finally {
    localBusy.value = false
  }
}

function onSubmit() {
  if (isPatient.value) {
    cancelAsPatient()
  } else {
    emit('confirm', { revokeAccess: revokeAccess.value })
  }
}
</script>

<template>
  <dialog
    ref="dialog"
    class="m-auto w-full max-w-lg rounded-xl border-2 border-blue-900 bg-white p-0 text-blue-950 backdrop:bg-slate-900/50"
    aria-labelledby="cancel-dialog-title"
    aria-describedby="cancel-dialog-desc"
    @close="emit('close')"
  >
    <form v-if="appointment" class="space-y-4 p-5" @submit.prevent="onSubmit">
      <div class="flex items-start justify-between gap-3">
        <div>
          <h2 id="cancel-dialog-title" class="text-xl font-bold">{{ t.title }}</h2>
          <p class="text-sm">{{ t.subtitle }}</p>
        </div>
        <!-- Decorative: the heading already conveys the warning -->
        <span
          aria-hidden="true"
          class="flex size-6 shrink-0 items-center justify-center rounded-full bg-red-600 text-sm font-bold text-white"
        >
          !
        </span>
      </div>

      <div id="cancel-dialog-desc" class="grid gap-x-6 gap-y-2 text-sm min-[26rem]:grid-cols-2">
        <div class="space-y-2">
          <p class="font-bold">{{ formatDialogDate(appointment.startTime) }}</p>
          <p class="font-bold">{{ formatRange(appointment.startTime, appointment.endTime) }}</p>
          <dl>
            <div class="flex flex-wrap gap-x-1">
              <template v-if="viewerRole === 'specialist'">
                <dt>{{ c.patient }}:</dt>
                <dd class="font-semibold">{{ appointment.patientName }}</dd>
              </template>
              <template v-else>
                <dt>{{ c.doctor }}:</dt>
                <dd class="font-semibold">{{ appointment.specialistName }}</dd>
              </template>
            </div>
          </dl>
        </div>
        <dl class="space-y-2">
          <div class="flex flex-wrap gap-x-1">
            <dt>{{ c.treatment }}:</dt>
            <dd class="font-semibold">{{ treatmentNames(appointment) }}</dd>
          </div>
          <div class="flex flex-wrap gap-x-1">
            <dt>{{ c.specialty }}:</dt>
            <dd class="font-semibold">{{ appointment.specialtyName }}</dd>
          </div>
          <div class="flex flex-wrap gap-x-1">
            <dt>{{ c.location }}:</dt>
            <dd class="font-semibold">{{ appointment.locationName }}</dd>
          </div>
        </dl>
      </div>

      <p v-if="viewerRole !== 'patient'" class="text-sm">{{ t.emailNote }}</p>

      <!-- Record access (AC 2.4.4): patients always see one of the three variants -->
      <fieldset v-if="appointment.actions?.asksRevokeAccess" class="text-sm">
        <legend class="font-semibold">{{ t.revokeAccessQuestion }}</legend>
        <label class="mt-2 flex items-center gap-2">
          <input v-model="revokeAccess" type="checkbox" class="size-4" />
          {{ t.revokeAccessLabel }}
        </label>
      </fieldset>
      <p
        v-else-if="appointment.actions?.revokesAccessAutomatically"
        class="rounded-md bg-slate-50 p-2 text-sm"
      >
        {{ t.revokesAutomatically }}
      </p>
      <p v-else-if="isPatient" class="rounded-md bg-slate-50 p-2 text-sm">
        {{ t.keepsAccess }}
      </p>

      <p v-if="shownError" role="alert" class="rounded-md bg-rose-50 p-2 text-sm text-rose-900">
        {{ shownError }}
      </p>

      <div class="flex flex-wrap items-center justify-between gap-2">
        <!-- Safe option gets the initial focus so Enter never cancels by accident -->
        <button
          type="button"
          autofocus
          :disabled="isBusy"
          class="rounded-md border border-blue-900 bg-white px-4 py-2 text-sm font-semibold text-blue-900 hover:bg-blue-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700 disabled:opacity-60"
          @click="emit('close')"
        >
          {{ t.keep }}
        </button>
        <button
          type="submit"
          :disabled="isBusy"
          class="rounded-md bg-red-900 px-4 py-2 text-sm font-semibold text-white hover:bg-red-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700 disabled:opacity-60"
        >
          {{ t.confirm }}
        </button>
      </div>
    </form>
  </dialog>
</template>