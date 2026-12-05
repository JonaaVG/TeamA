<script setup>
import { computed, ref } from 'vue'
import { Check } from 'lucide-vue-next'
import nl from '@/features/patients/nl.json'
import { slotKey, timeLabel, dayLabel, fullDayLabel } from '@/features/patients/utils/scheduleHelpers'

const props = defineProps({
  day: { type: Object, required: true },
  selectedSlot: { type: [Object, String], default: null },
})
const emit = defineEmits(['select'])

const t = nl.schedule
const activeKey = ref(null) // last focused slot of this day

const selectedKey = computed(() => (props.selectedSlot ? slotKey(props.selectedSlot) : null))

// Roving tabindex: exactly one slot per day is reachable with Tab
const tabStopKey = computed(() => {
  const keys = props.day.slots.map(slotKey)
  if (selectedKey.value && keys.includes(selectedKey.value)) return selectedKey.value
  if (activeKey.value && keys.includes(activeKey.value)) return activeKey.value
  return keys[0] ?? null
})

function isSelected(slot) {
  return selectedKey.value === slotKey(slot)
}

function slotAriaLabel(slot) {
  return t.slotLabel
    .replace('{time}', timeLabel(slot))
    .replace('{day}', fullDayLabel(props.day.date))
}

function onKeydown(event, index) {
  const last = props.day.slots.length - 1
  let next
  if (event.key === 'ArrowDown') next = index + 1
  else if (event.key === 'ArrowUp') next = index - 1
  else if (event.key === 'Home') next = 0
  else if (event.key === 'End') next = last
  else return

  event.preventDefault()
  if (next < 0 || next > last) return

  // Options are direct children of the listbox element
  event.currentTarget.parentElement.querySelectorAll('[role="option"]')[next]?.focus()
}
</script>

<template>
  <section
    :aria-labelledby="`day-${day.date}`"
    class="rounded-lg border border-slate-300 bg-white p-3"
  >
    <h3 :id="`day-${day.date}`" class="text-center font-bold">
      <span aria-hidden="true">{{ dayLabel(day.date) }}</span>
      <span class="sr-only">{{ fullDayLabel(day.date) }}</span>
    </h3>

    <!--
      A listbox (instead of ul/li with buttons) makes screen readers switch to focus mode,
      so the arrow keys reach onKeydown instead of moving the virtual cursor.
      It also announces the position ("3 of 5") and the selected state by itself.
    -->
    <div
      v-if="day.slots.length"
      role="listbox"
      :aria-label="t.dayTimesLabel.replace('{day}', fullDayLabel(day.date))"
      class="mt-3 flex max-h-64 flex-col gap-2 overflow-y-auto pr-1"
    >
      <button
        v-for="(slot, index) in day.slots"
        :key="slotKey(slot)"
        type="button"
        role="option"
        :tabindex="tabStopKey === slotKey(slot) ? 0 : -1"
        :aria-selected="isSelected(slot)"
        :aria-label="slotAriaLabel(slot)"
        class="flex w-full items-center justify-center gap-1.5 rounded-md border px-2 py-1.5 text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-1"
        :class="
          isSelected(slot)
            ? 'border-[#12356b] bg-[#12356b] text-white'
            : 'border-slate-400 bg-white hover:bg-[#eaf3fc]'
        "
        @click="emit('select', slot)"
        @focus="activeKey = slotKey(slot)"
        @keydown="onKeydown($event, index)"
      >
        <Check v-if="isSelected(slot)" class="h-4 w-4" aria-hidden="true" />
        {{ timeLabel(slot) }}
      </button>
    </div>
    <p v-else class="mt-3 text-center text-sm">{{ t.noTimesForDay }}</p>
  </section>
</template>