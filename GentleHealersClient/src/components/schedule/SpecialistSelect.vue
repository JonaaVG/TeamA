<script setup>
import { computed } from 'vue'
import nl from '@/features/patients/nl.json'

const props = defineProps({
  specialists: { type: Array, required: true },
  modelValue: { type: [String, Number], default: null },
})
const emit = defineEmits(['update:modelValue'])

const t = nl.schedule

const selected = computed({
  get: () => props.modelValue,
  set: (value) => emit('update:modelValue', value),
})
</script>

<template>
  <section class="mt-6">
    <label for="specialist" class="block text-lg font-bold">{{ t.specialistsLabel }}</label>
    <p v-if="!specialists.length" class="mt-2 text-sm">{{ t.noSpecialists }}</p>
    <select
      v-else
      id="specialist"
      v-model="selected"
      class="mt-2 w-full max-w-xs rounded-md border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
    >
      <option :value="null" disabled>{{ t.specialistPlaceholder }}</option>
      <option v-for="s in specialists" :key="s.specialistId" :value="s.specialistId">
        {{ s.fullName }}
      </option>
    </select>
  </section>
</template>