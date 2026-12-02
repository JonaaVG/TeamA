<script setup>
import { computed } from 'vue'
import nl from '@/features/patients/nl.json'

const props = defineProps({
  context: { type: Object, required: true },
})

const t = nl.schedule
const SLOT_MINUTES = 15

const isFollowUpContext = computed(() => {
  return Boolean(
    props.context?.isFollowUp ||
      props.context?.previousAppointmentId ||
      props.context?.previousAppointmentDate ||
      props.context?.previousAppointmentStartTime ||
      (!props.context?.referredBy && !props.context?.referredAt && props.context?.patientName)
  )
})

const patientName = computed(() => {
  return (
    props.context?.patientName ??
    props.context?.patientFullName ??
    ([props.context?.patientFirstName, props.context?.patientLastName].filter(Boolean).join(' ') ||
      'Onbekende patiënt')
  )
})

const previousAppointmentDateFormatted = computed(() => {
  const rawDate =
    props.context?.previousAppointmentDate ??
    props.context?.previousAppointmentStartTime ??
    props.context?.lastAppointmentDate ??
    props.context?.previousAppointment?.startTime ??
    props.context?.previousAppointment?.date ??
    null

  if (!rawDate) return 'Niet beschikbaar'
  const parsed = new Date(rawDate)
  if (Number.isNaN(parsed.getTime())) return String(rawDate)
  return parsed.toLocaleDateString('nl-NL', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  })
})

const specialtyName = computed(() => {
  return (
    props.context?.specialtyName ??
    props.context?.specialismName ??
    props.context?.departmentName ??
    props.context?.specialty ??
    'Niet opgegeven'
  )
})

const durationMinutes = computed(() => {
  const quarters = props.context?.durationQuarters ?? props.context?.DurationQuarters ?? null
  if (typeof quarters === 'number') return quarters * SLOT_MINUTES
  return props.context?.duration ?? props.context?.durationMinutes ?? ''
})

const referredLine = computed(() => {
  const date = props.context?.referredAt
    ? new Date(props.context.referredAt).toLocaleDateString('nl-NL', {
        day: '2-digit',
        month: '2-digit',
        year: 'numeric',
      })
    : ''
  const durationText = durationMinutes.value ? `${durationMinutes.value}` : ''
  return t.referredBy
    .replace('{name}', props.context?.referredBy ?? '')
    .replace('{date}', date)
    .replace('{duration}', durationText)
})
</script>

<template>
  <section class="mt-5 rounded-lg border border-slate-300 bg-white p-4">
    <template v-if="isFollowUpContext">
      <div class="flex items-start justify-between gap-4">
        <h2 class="text-lg font-bold">{{ specialtyName }}</h2>
        <span class="shrink-0 text-sm">{{ t.selected }}</span>
      </div>
      <dl class="mt-3 grid grid-cols-1 gap-2 text-sm sm:grid-cols-2">
        <div>
          <dt class="text-slate-600">Patiënt</dt>
          <dd class="font-medium text-[#12356b]">{{ patientName }}</dd>
        </div>
        <div>
          <dt class="text-slate-600">Datum vorige afspraak</dt>
          <dd class="font-medium text-[#12356b]">{{ previousAppointmentDateFormatted }}</dd>
        </div>
      </dl>
    </template>

    <template v-else>
      <div class="flex items-start justify-between gap-4">
        <h2 class="text-lg font-bold">{{ specialtyName }}</h2>
        <span class="shrink-0 text-sm">{{ t.selected }}</span>
      </div>
      <p class="mt-3 text-sm">{{ referredLine }}</p>
    </template>
  </section>
</template>