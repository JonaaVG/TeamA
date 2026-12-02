<script setup>
import { ChevronLeft, ChevronRight } from 'lucide-vue-next'
import nl from '@/features/patients/nl.json'

defineProps({
  weekLabel: { type: String, required: true },
  canGoPrevious: Boolean,
  canGoNext: Boolean,
  disabled: Boolean,
})
const emit = defineEmits(['change']) // emits -1 or 1

const t = nl.schedule
const buttonClass =
  'inline-flex items-center gap-1 rounded px-1 py-1 enabled:hover:underline disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]'
</script>

<template>
  <nav :aria-label="t.weekNavLabel" class="mt-5 flex items-center justify-between text-sm">
    <button
      type="button"
      :aria-label="t.previousWeekLabel"
      :disabled="!canGoPrevious || disabled"
      :class="buttonClass"
      @click="emit('change', -1)"
    >
      <ChevronLeft class="h-4 w-4" aria-hidden="true" />{{ t.previousWeek }}
    </button>
    <span class="font-medium" aria-live="polite" aria-atomic="true">{{ weekLabel }}</span>
    <button
      type="button"
      :aria-label="t.nextWeekLabel"
      :disabled="!canGoNext || disabled"
      :class="buttonClass"
      @click="emit('change', 1)"
    >
      {{ t.nextWeek }}<ChevronRight class="h-4 w-4" aria-hidden="true" />
    </button>
  </nav>
</template>