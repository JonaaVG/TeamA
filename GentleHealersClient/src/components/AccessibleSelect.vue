<template>
  <div ref="root" class="accessible-select">
    <button
      :id="id"
      ref="trigger"
      type="button"
      role="combobox"
      class="select-trigger"
      :disabled="disabled"
      :aria-required="required ? 'true' : undefined"
      :aria-expanded="isOpen"
      :aria-controls="listboxId"
      :aria-activedescendant="isOpen && activeIndex >= 0 ? optionId(activeIndex) : undefined"
      :aria-describedby="describedBy || undefined"
      aria-haspopup="listbox"
      @click="toggleList"
      @keydown="onKeydown"
    >
      <span>{{ selectedLabel || placeholder }}</span>
      <span class="select-chevron" aria-hidden="true">▾</span>
    </button>

    <ul :id="listboxId" v-show="isOpen" class="select-listbox" role="listbox">
      <li
        v-for="(option, index) in options"
        :id="optionId(index)"
        :key="option.value"
        class="select-option"
        :class="{ 'is-active': index === activeIndex }"
        role="option"
        :aria-selected="String(option.value) === String(modelValue)"
        @mousedown.prevent
        @click="commit(index)"
      >
        {{ option.label }}
      </li>
    </ul>
  </div>
</template>

<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'

const props = defineProps({
  id: { type: String, required: true },
  modelValue: { type: [String, Number], default: '' },
  options: { type: Array, default: () => [] },
  placeholder: { type: String, default: 'Kies een optie' },
  describedBy: { type: String, default: '' },
  disabled: { type: Boolean, default: false },
  required: { type: Boolean, default: false },
})

const emit = defineEmits(['update:modelValue', 'tab-commit'])
const root = ref(null)
const trigger = ref(null)
const isOpen = ref(false)
const activeIndex = ref(-1)
let typedPrefix = ''
let typeaheadTimer

const listboxId = computed(() => `${props.id}-listbox`)
const selectedIndex = computed(() => props.options.findIndex((option) => String(option.value) === String(props.modelValue)))
const selectedLabel = computed(() => props.options[selectedIndex.value]?.label ?? '')

function optionId(index) {
  return `${listboxId.value}-option-${index}`
}

function openList(initialIndex = selectedIndex.value) {
  isOpen.value = true
  activeIndex.value = initialIndex
}

function closeList() {
  isOpen.value = false
  activeIndex.value = -1
}

function commit(index, restoreFocus = true) {
  const option = props.options[index]
  if (!option) return
  emit('update:modelValue', option.value)
  closeList()
  if (restoreFocus) trigger.value?.focus()
}

function moveActive(direction) {
  if (!props.options.length) return
  if (!isOpen.value) {
    openList(direction > 0 ? 0 : props.options.length - 1)
    return
  }
  activeIndex.value = activeIndex.value < 0
    ? (direction > 0 ? 0 : props.options.length - 1)
    : (activeIndex.value + direction + props.options.length) % props.options.length
}

function normalize(value) {
  return value.toLocaleLowerCase('nl').normalize('NFD').replace(/[\u0300-\u036f]/g, '')
}

function handleTypeahead(character) {
  typedPrefix += normalize(character)
  clearTimeout(typeaheadTimer)
  typeaheadTimer = window.setTimeout(() => { typedPrefix = '' }, 700)

  const start = activeIndex.value >= 0 && typedPrefix.length === 1 ? activeIndex.value + 1 : 0
  const ordered = [...props.options.slice(start), ...props.options.slice(0, start)]
  const match = ordered.findIndex((option) => normalize(option.label).startsWith(typedPrefix))
  if (match >= 0) {
    activeIndex.value = props.options.indexOf(ordered[match])
    isOpen.value = true
  }
}

function onKeydown(event) {
  if (event.key === 'ArrowDown') {
    event.preventDefault()
    moveActive(1)
  } else if (event.key === 'ArrowUp') {
    event.preventDefault()
    moveActive(-1)
  } else if (event.key === 'Home' && isOpen.value) {
    event.preventDefault()
    activeIndex.value = 0
  } else if (event.key === 'End' && isOpen.value) {
    event.preventDefault()
    activeIndex.value = props.options.length - 1
  } else if (event.key === 'Enter' || (event.key === ' ' && !isOpen.value)) {
    event.preventDefault()
    if (!isOpen.value) openList(selectedIndex.value >= 0 ? selectedIndex.value : 0)
    else if (activeIndex.value >= 0) commit(activeIndex.value)
  } else if (event.key === 'Tab') {
    if (isOpen.value && activeIndex.value >= 0) {
      event.preventDefault()
      const selectedValue = props.options[activeIndex.value]?.value
      commit(activeIndex.value, false)
      emit('tab-commit', selectedValue)
    } else {
      closeList()
    }
  } else if (event.key === 'Escape' && isOpen.value) {
    event.preventDefault()
    closeList()
  } else if (event.key.length === 1 && !event.ctrlKey && !event.altKey && !event.metaKey) {
    event.preventDefault()
    handleTypeahead(event.key)
  }
}

function toggleList() {
  if (isOpen.value) closeList()
  else openList(selectedIndex.value)
}

function handleOutsidePointer(event) {
  if (!root.value?.contains(event.target)) closeList()
}

function focus() {
  trigger.value?.focus()
}

defineExpose({ focus })

onMounted(() => document.addEventListener('pointerdown', handleOutsidePointer))
onUnmounted(() => {
  document.removeEventListener('pointerdown', handleOutsidePointer)
  clearTimeout(typeaheadTimer)
})
</script>

<style scoped>
.accessible-select { position: relative; min-width: 0; }
.select-trigger {
  display: flex; width: 100%; min-height: 44px; align-items: center; justify-content: space-between; gap: 12px;
  border: 1px solid #9aacc3; border-radius: 8px; padding: 9px 12px; background: #fff; color: #172b45;
  font: inherit; font-weight: 400; text-align: left; cursor: pointer;
}
.select-trigger:disabled { cursor: not-allowed; opacity: .6; }
.select-trigger:focus-visible { outline: 3px solid #0876d1; outline-offset: 3px; }
.select-chevron { color: #12366a; }
.select-listbox {
  position: absolute; z-index: 20; top: calc(100% + 4px); left: 0; right: 0; max-height: 15rem; overflow-y: auto;
  margin: 0; padding: 4px; list-style: none; border: 1px solid #9aacc3; border-radius: 8px; background: #fff;
  box-shadow: 0 4px 12px #153b7026;
}
.select-option { padding: 8px 10px; border-radius: 5px; color: #172b45; cursor: pointer; }
.select-option[aria-selected="true"] { font-weight: 700; }
.select-option.is-active { outline: 2px solid #0876d1; background: #eaf4fd; }
</style>
