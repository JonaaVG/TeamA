<script setup>
import { ref, watch } from 'vue'
import nl from '@/features/appointments/nl.json'
import { formatDate, formatRange } from '@/features/appointments/appointmentFormat.js'

const t = nl.appointments.statusDialog
const statusLabels = nl.appointments.status

const props = defineProps({
  appointment: { type: Object, default: null },
  busy: { type: Boolean, default: false },
  error: { type: String, default: '' },
})
const emit = defineEmits(['confirm', 'close'])

// Cancelling goes through the cancel dialog because it has side effects
const options = ['Completed', 'No show']

const dialog = ref(null)
const selected = ref('')

watch(
  () => props.appointment,
  (appointment) => {
    if (appointment) {
      selected.value = ''
      dialog.value?.showModal()
    } else {
      dialog.value?.close()
    }
  },
  { flush: 'post' },
)
</script>

<template>
  <dialog
    ref="dialog"
    class="m-auto w-full max-w-md rounded-lg p-0 backdrop:bg-slate-900/50"
    aria-labelledby="status-dialog-title"
    @close="emit('close')"
  >
    <form
      v-if="appointment"
      class="space-y-4 p-6"
      @submit.prevent="emit('confirm', { status: selected })"
    >
      <h2 id="status-dialog-title" class="text-lg font-semibold text-slate-900">
        {{ t.title }}
      </h2>
      <p class="text-sm text-slate-700">
        {{ formatDate(appointment.startTime) }},
        {{ formatRange(appointment.startTime, appointment.endTime) }}
      </p>

      <fieldset class="space-y-2 text-sm text-slate-700">
        <legend class="font-medium text-slate-900">{{ t.legend }}</legend>
        <label v-for="status in options" :key="status" class="flex items-center gap-2">
          <input v-model="selected" type="radio" name="status" :value="status" class="size-4" />
          {{ statusLabels[status] }}
        </label>
      </fieldset>
      <p v-if="selected === 'No show'" class="rounded-md bg-slate-50 p-2 text-sm text-slate-700">
        {{ t.noShowHint }}
      </p>

      <p v-if="error" role="alert" class="rounded-md bg-rose-50 p-2 text-sm text-rose-900">
        {{ error }}
      </p>

      <div class="flex justify-end gap-2">
        <button
          type="button"
          class="rounded-md border border-slate-300 px-3 py-1.5 text-sm font-medium text-slate-800 hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700"
          @click="emit('close')"
        >
          {{ t.close }}
        </button>
        <button
          type="submit"
          :disabled="busy || !selected"
          class="rounded-md bg-teal-700 px-3 py-1.5 text-sm font-medium text-white hover:bg-teal-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700 disabled:opacity-60"
        >
          {{ t.confirm }}
        </button>
      </div>
    </form>
  </dialog>
</template>