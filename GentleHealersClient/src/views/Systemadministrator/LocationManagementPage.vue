<template>
  <main class="min-h-screen bg-[#eaf2fb] p-6 text-blue-950">
    <h1 class="mb-6 text-2xl font-bold">{{ t.title }}</h1>

    <p v-if="loading" role="status">{{ t.loading }}</p>

    <div v-else-if="loadError" role="alert" class="rounded-lg border border-red-300 bg-red-50 p-4">
      <p>{{ t.loadError }}</p>
      <button type="button" class="mt-2 underline" @click="load">{{ t.retry }}</button>
    </div>

    <div v-else class="grid gap-6 lg:grid-cols-[18rem_1fr]">
      <!-- Location list -->
      <nav :aria-label="t.listLabel">
        <ul class="space-y-2">
          <li v-for="location in locations" :key="location.locationId">
            <button
              type="button"
              class="w-full rounded-lg border px-4 py-3 text-left focus:outline-none focus-visible:ring-2 focus-visible:ring-blue-700"
              :class="
                location.locationId === selectedId
                  ? 'border-blue-900 bg-white font-semibold'
                  : 'border-blue-200 bg-white/60 hover:bg-white'
              "
              :aria-current="location.locationId === selectedId ? 'true' : undefined"
              @click="select(location)"
            >
              <span class="block">{{ location.name }}</span>
              <span class="block text-sm font-normal text-blue-900/70">{{ location.city }}</span>
            </button>
          </li>
        </ul>
        <p v-if="!locations.length">{{ t.empty }}</p>
      </nav>

      <!-- Edit form -->
      <form v-if="form" class="space-y-8 rounded-lg border border-blue-200 bg-white p-6" novalidate @submit.prevent="save">
        <fieldset class="grid gap-4 sm:grid-cols-6">
          <legend class="mb-2 text-lg font-semibold">{{ t.details }}</legend>

          <div class="sm:col-span-6">
            <label for="loc-name" class="mb-1 block text-sm font-medium">{{ t.fields.name }}</label>
            <input id="loc-name" v-model="form.name" type="text" class="form-field" :aria-invalid="!!errors.name" :aria-describedby="errors.name ? 'err-name' : undefined" />
            <p v-if="errors.name" id="err-name" class="form-error">{{ errors.name }}</p>
          </div>

          <div class="sm:col-span-3">
            <label for="loc-street" class="mb-1 block text-sm font-medium">{{ t.fields.street }}</label>
            <input id="loc-street" v-model="form.street" type="text" class="form-field" :aria-invalid="!!errors.street" :aria-describedby="errors.street ? 'err-street' : undefined" />
            <p v-if="errors.street" id="err-street" class="form-error">{{ errors.street }}</p>
          </div>

          <div class="sm:col-span-1">
            <label for="loc-number" class="mb-1 block text-sm font-medium">{{ t.fields.houseNumber }}</label>
            <input id="loc-number" v-model.number="form.houseNumber" type="number" min="1" class="form-field" :aria-invalid="!!errors.houseNumber" :aria-describedby="errors.houseNumber ? 'err-number' : undefined" />
            <p v-if="errors.houseNumber" id="err-number" class="form-error">{{ errors.houseNumber }}</p>
          </div>

          <div class="sm:col-span-2">
            <label for="loc-addition" class="mb-1 block text-sm font-medium">{{ t.fields.houseNumberAddition }}</label>
            <input id="loc-addition" v-model="form.houseNumberAddition" type="text" maxlength="10" class="form-field" />
          </div>

          <div class="sm:col-span-2">
            <label for="loc-postal" class="mb-1 block text-sm font-medium">{{ t.fields.postalCode }}</label>
            <input id="loc-postal" v-model="form.postalCode" type="text" autocomplete="postal-code" class="form-field" :aria-invalid="!!errors.postalCode" :aria-describedby="errors.postalCode ? 'err-postal' : undefined" />
            <p v-if="errors.postalCode" id="err-postal" class="form-error">{{ errors.postalCode }}</p>
          </div>

          <div class="sm:col-span-4">
            <label for="loc-city" class="mb-1 block text-sm font-medium">{{ t.fields.city }}</label>
            <input id="loc-city" v-model="form.city" type="text" class="form-field" :aria-invalid="!!errors.city" :aria-describedby="errors.city ? 'err-city' : undefined" />
            <p v-if="errors.city" id="err-city" class="form-error">{{ errors.city }}</p>
          </div>
        </fieldset>

        <fieldset>
          <legend class="mb-3 text-lg font-semibold">{{ t.openingHours }}</legend>
          <ul class="divide-y divide-blue-100">
            <li v-for="h in form.openingHours" :key="h.dayOfWeek" class="flex flex-wrap items-center gap-x-6 gap-y-2 py-3">
              <span class="w-28 font-medium">{{ t.days[DAY_KEYS[h.dayOfWeek]] }}</span>

              <label class="flex items-center gap-2">
                <input v-model="h.isClosed" type="checkbox" class="h-4 w-4" />
                {{ t.closed }}
              </label>

              <template v-if="!h.isClosed">
                <label class="flex items-center gap-2">
                  <span class="text-sm">{{ t.from }}</span>
                  <input v-model="h.openingTime" type="time" class="form-field w-auto" :aria-invalid="!!errors[`hours.${h.dayOfWeek}`]" />
                </label>
                <label class="flex items-center gap-2">
                  <span class="text-sm">{{ t.until }}</span>
                  <input v-model="h.closingTime" type="time" class="form-field w-auto" :aria-invalid="!!errors[`hours.${h.dayOfWeek}`]" />
                </label>
              </template>

              <p v-if="errors[`hours.${h.dayOfWeek}`]" class="form-error w-full">{{ errors[`hours.${h.dayOfWeek}`] }}</p>
            </li>
          </ul>
        </fieldset>

        <div class="flex flex-wrap items-center gap-4">
          <button
            type="submit"
            class="rounded-lg bg-blue-900 px-5 py-2 font-medium text-white hover:bg-blue-800 focus:outline-none focus-visible:ring-2 focus-visible:ring-blue-700 focus-visible:ring-offset-2 disabled:opacity-50"
            :disabled="saving || !isDirty"
          >
            {{ saving ? t.saving : t.save }}
          </button>
          <button
            type="button"
            class="rounded-lg border border-blue-300 px-5 py-2 hover:bg-blue-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-blue-700 disabled:opacity-50"
            :disabled="saving || !isDirty"
            @click="reset"
          >
            {{ t.cancel }}
          </button>

          <!-- Live region so screen readers announce the result -->
          <p aria-live="polite" class="text-sm">
            <span v-if="saveStatus === 'saved'" class="text-green-800">{{ t.saved }}</span>
            <span v-else-if="saveStatus === 'error'" class="text-red-700">{{ t.saveError }}</span>
          </p>
        </div>
      </form>
    </div>
  </main>
</template>

<script setup>
// Admin page: edit location details and weekly opening hours per location.

import { ref, computed, onMounted } from 'vue'
import api from '@/services/api' // assumption: your configured axios instance
import nl from '@/features/administrator/nl.json'

// Same pattern as the other pages: t is a plain object, use t.key (not t('key'))
const t = nl.locations

// DayOfWeek in the database: 1 = Monday ... 7 = Sunday
const DAYS = [1, 2, 3, 4, 5, 6, 7]
const DAY_KEYS = { 1: 'mon', 2: 'tue', 3: 'wed', 4: 'thu', 5: 'fri', 6: 'sat', 7: 'sun' }

const locations = ref([])
const selectedId = ref(null)
const form = ref(null)
const snapshot = ref('')
const errors = ref({})
const loading = ref(true)
const loadError = ref(false)
const saving = ref(false)
const saveStatus = ref('idle') // 'idle' | 'saved' | 'error'

// Convert "09:00:00" from the API to "09:00" for <input type="time">
const toInputTime = (value) => (value ? value.slice(0, 5) : '')

// Build an editable form model with exactly one row per weekday
function toForm(location) {
  const hours = DAYS.map((day) => {
    const row = (location.openingHours || []).find((h) => h.dayOfWeek === day)
    return {
      dayOfWeek: day,
      isClosed: row ? row.isClosed : true,
      openingTime: row ? toInputTime(row.openingTime) : '',
      closingTime: row ? toInputTime(row.closingTime) : '',
    }
  })
  return {
    locationId: location.locationId,
    name: location.name ?? '',
    street: location.street ?? '',
    houseNumber: location.houseNumber ?? null,
    houseNumberAddition: location.houseNumberAddition ?? '',
    postalCode: location.postalCode ?? '',
    city: location.city ?? '',
    openingHours: hours,
  }
}

const isDirty = computed(() => form.value && JSON.stringify(form.value) !== snapshot.value)

function select(location) {
  if (location.locationId === selectedId.value) return
  if (isDirty.value && !window.confirm(t.discardConfirm)) return
  selectedId.value = location.locationId
  form.value = toForm(location)
  snapshot.value = JSON.stringify(form.value)
  errors.value = {}
  saveStatus.value = 'idle'
}

async function load() {
  loading.value = true
  loadError.value = false
  try {
    const { data } = await api.get('/admin/locations')
    locations.value = data
    if (data.length) select(data[0])
  } catch {
    loadError.value = true
  } finally {
    loading.value = false
  }
}

function validate() {
  const e = {}
  const f = form.value
  if (!f.name.trim()) e.name = t.errors.required
  if (!f.street.trim()) e.street = t.errors.required
  if (!f.houseNumber || f.houseNumber < 1) e.houseNumber = t.errors.required
  if (!f.city.trim()) e.city = t.errors.required
  // Dutch postal code: 4 digits (not starting with 0) + 2 letters, optional space
  if (!/^[1-9][0-9]{3}\s?[A-Za-z]{2}$/.test(f.postalCode.trim())) {
    e.postalCode = t.errors.postalCode
  }
  for (const h of f.openingHours) {
    if (h.isClosed) continue
    if (!h.openingTime || !h.closingTime) {
      e[`hours.${h.dayOfWeek}`] = t.errors.timesRequired
    } else if (h.closingTime <= h.openingTime) {
      e[`hours.${h.dayOfWeek}`] = t.errors.closingAfterOpening
    }
  }
  errors.value = e
  return Object.keys(e).length === 0
}

async function save() {
  saveStatus.value = 'idle'
  if (!validate()) return
  saving.value = true
  const f = form.value
  const payload = {
    name: f.name.trim(),
    street: f.street.trim(),
    houseNumber: f.houseNumber,
    houseNumberAddition: f.houseNumberAddition.trim() || null,
    postalCode: f.postalCode.trim().toUpperCase(),
    city: f.city.trim(),
    openingHours: f.openingHours.map((h) => ({
      dayOfWeek: h.dayOfWeek,
      isClosed: h.isClosed,
      // Closed days never store times
      openingTime: h.isClosed ? null : `${h.openingTime}:00`,
      closingTime: h.isClosed ? null : `${h.closingTime}:00`,
    })),
  }
  try {
    const { data } = await api.put(`/admin/locations/${f.locationId}`, payload)
    const index = locations.value.findIndex((l) => l.locationId === data.locationId)
    if (index !== -1) locations.value[index] = data
    form.value = toForm(data)
    snapshot.value = JSON.stringify(form.value)
    saveStatus.value = 'saved'
  } catch {
    saveStatus.value = 'error'
  } finally {
    saving.value = false
  }
}

function reset() {
  const original = locations.value.find((l) => l.locationId === selectedId.value)
  if (!original) return
  form.value = toForm(original)
  snapshot.value = JSON.stringify(form.value)
  errors.value = {}
  saveStatus.value = 'idle'
}

onMounted(load)
</script>