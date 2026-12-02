<script setup>
import { computed } from 'vue'
import nl from '@/features/patients/nl.json'

const props = defineProps({
  context: { type: Object, required: true },
})

const t = nl.schedule
const SLOT_MINUTES = 15

const durationMinutes = computed(() => {
  const quarters = props.context.durationQuarters ?? props.context.DurationQuarters ?? null
  if (typeof quarters === 'number') return quarters * SLOT_MINUTES
  return props.context.duration ?? props.context.durationMinutes ?? ''
})

const referredLine = computed(() => {
  const date = new Date(props.context.referredAt).toLocaleDateString('nl-NL', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  })
  const durationText = durationMinutes.value ? `${durationMinutes.value}` : ''
  return t.referredBy
    .replace('{name}', props.context.referredBy)
    .replace('{date}', date)
    .replace('{duration}', durationText)
})
</script>

<template>
  <section class="mt-5 rounded-lg border border-slate-300 bg-white p-4">
    <div class="flex items-start justify-between gap-4">
      <h2 class="text-lg font-bold">{{ context.specialtyName }}</h2>
      <span class="shrink-0 text-sm">{{ t.selected }}</span>
    </div>
    <p class="mt-3 text-sm">{{ referredLine }}</p>
  </section>
</template>