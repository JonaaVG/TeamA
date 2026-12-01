<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Check, ChevronLeft, ChevronRight } from 'lucide-vue-next'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'

const props = defineProps({
  referralTreatmentId: {
    type: [String, Number],
    required: false,
    default: null,
  },
})

const t = nl.schedule
const MAX_WEEKS_AHEAD = 26

const route = useRoute()
const router = useRouter()
const referralTreatmentId = computed(
  () => props.referralTreatmentId ?? route.params.referralTreatmentId
)

const context = ref(null)
const specialists = ref([])
const selectedSpecialistId = ref(null)
const weekStart = ref(mondayOf(new Date()))
const days = ref([]) // [{ date, slots: [{ start, end }] | string[] }]
const selectedSlot = ref(null)

const loadingContext = ref(true)
const loadingSchedule = ref(false)
const loadError = ref('')
const scheduleError = ref('')
let scheduleRequest = 0

// ---------- datum-helpers (lokale tijd, geen UTC-verschuiving)
function mondayOf(date) {
  const d = new Date(date.getFullYear(), date.getMonth(), date.getDate())
  d.setDate(d.getDate() - ((d.getDay() + 6) % 7))
  return d
}

function addDays(date, daysToAdd) {
  const d = new Date(date.getFullYear(), date.getMonth(), date.getDate() + daysToAdd)
  return d
}

function toDateParam(date) {
  const m = String(date.getMonth() + 1).padStart(2, '0')
  const d = String(date.getDate()).padStart(2, '0')
  return `${date.getFullYear()}-${m}-${d}`
}

function slotStartIso(slot) {
  return typeof slot === 'string' ? slot : slot?.start ?? ''
}

function slotKey(slot) {
  if (typeof slot === 'string') return slot
  return `${slot?.start ?? ''}_${slot?.end ?? ''}`
}

const currentMonday = mondayOf(new Date())
const weeksAhead = computed(() =>
  Math.round((weekStart.value - currentMonday) / (7 * 24 * 60 * 60 * 1000))
)
const canGoPrevious = computed(() => weeksAhead.value > 0)
const canGoNext = computed(() => weeksAhead.value < MAX_WEEKS_AHEAD)

// ---------- weergave
const selectedSpecialistName = computed(
  () => specialists.value.find((s) => s.specialistId === selectedSpecialistId.value)?.fullName ?? ''
)
const SLOT_MINUTES = 15

const durationMinutes = computed(() => {
  const quarters =
    context.value?.durationQuarters ??
    context.value?.DurationQuarters ??
    null
  if (typeof quarters === 'number') {
    return quarters * SLOT_MINUTES
  }
  return context.value?.duration ?? context.value?.durationMinutes ?? ''
})
const referredLine = computed(() => {
  if (!context.value) return ''
  const date = new Date(context.value.referredAt).toLocaleDateString('nl-NL', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  })
  const durationText = durationMinutes.value ? `${durationMinutes.value}` : ''
  return t.referredBy
    .replace('{name}', context.value.referredBy)
    .replace('{date}', date)
    .replace('{duration}', durationText)
})
const weekLabel = computed(() => {
  const first = days.value.length ? new Date(days.value[0].date) : weekStart.value
  const last = days.value.length ? new Date(days.value[days.value.length - 1].date) : addDays(weekStart.value, 6)
  const full = { day: 'numeric', month: 'long', year: 'numeric' }
  if (first.getMonth() === last.getMonth() && first.getFullYear() === last.getFullYear()) {
    return `${first.getDate()} - ${last.toLocaleDateString('nl-NL', full)}`
  }
  return `${first.toLocaleDateString('nl-NL', full)} - ${last.toLocaleDateString('nl-NL', full)}`
})

function dayLabel(iso) {
  const d = new Date(iso)
  const weekday = d.toLocaleDateString('nl-NL', { weekday: 'short' }).replace('.', '')
  return `${weekday.charAt(0).toUpperCase()}${weekday.slice(1)} ${d.getDate()}`
}

function timeLabel(slot) {
  const iso = slotStartIso(slot)
  return iso.length >= 16 ? iso.slice(11, 16) : iso
}

// ---------- data laden
async function loadContext() {
  loadingContext.value = true
  loadError.value = ''
  try {
    const id = referralTreatmentId.value
    const [contextRes, specialistsRes] = await Promise.allSettled([
      api.get(`/referral-treatments/${id}/scheduling`),
      api.get(`/referral-treatments/${id}/specialists`),
    ])

    if (contextRes.status === 'fulfilled') {
      context.value = contextRes.value.data
    }

    if (specialistsRes.status === 'fulfilled') {
      specialists.value = Array.isArray(specialistsRes.value.data)
        ? specialistsRes.value.data
        : specialistsRes.value.data?.specialists ?? []
    } else if (Array.isArray(context.value?.specialists)) {
      specialists.value = context.value.specialists
    }

    if (!context.value && !specialists.value.length) {
      throw new Error('Failed to load scheduling context')
    }

    selectedSpecialistId.value = specialists.value[0]?.specialistId ?? null
  } catch {
    loadError.value = t.loadError
  } finally {
    loadingContext.value = false
  }
}

async function loadSlots() {
  if (!selectedSpecialistId.value) {
    days.value = []
    return
  }

  const request = ++scheduleRequest
  loadingSchedule.value = true
  scheduleError.value = ''

  try {
    const { data } = await api.get(
      `/referral-treatments/${referralTreatmentId.value}/availability`,
      {
        params: {
          specialistId: selectedSpecialistId.value,
          weekStart: toDateParam(weekStart.value),
        },
      }
    )
    if (request !== scheduleRequest) return
    days.value = Array.isArray(data?.days) ? data.days : []
  } catch {
    if (request !== scheduleRequest) return
    days.value = []
    scheduleError.value = t.scheduleError
  } finally {
    if (request === scheduleRequest) {
      loadingSchedule.value = false
    }
  }
}

function changeWeek(offset) {
  const nextWeek = addDays(weekStart.value, offset * 7)
  const nextWeeksAhead = Math.round((nextWeek - currentMonday) / (7 * 24 * 60 * 60 * 1000))
  if (nextWeeksAhead < 0 || nextWeeksAhead > MAX_WEEKS_AHEAD) return
  weekStart.value = nextWeek
}

function selectSlot(slot) {
  selectedSlot.value = slot
}

function cancel() {
  router.back()
}

function planAppointment() {
  if (!selectedSlot.value || !selectedSpecialistId.value) return
  // TODO: boeken van de afspraak (volgende story): POST met referralTreatmentId,
  // selectedSpecialistId en selectedSlot
}

watch(selectedSpecialistId, () => {
  selectedSlot.value = null
  days.value = []
  loadSlots()
})

watch(weekStart, () => {
  selectedSlot.value = null
  loadSlots()
})

onMounted(loadContext)
</script>

<template>
  <main class="min-h-screen bg-[#eaf3fc] px-4 py-6 text-[#12356b] sm:px-8">
    <div class="mx-auto max-w-5xl">
      <h1 class="text-2xl font-bold">{{ t.title }}</h1>
      <p class="mt-1 text-sm">{{ t.subtitle }}</p>

      <p v-if="loadingContext" class="mt-6 text-sm">{{ t.loading }}</p>
      <p
        v-else-if="loadError"
        role="alert"
        class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
      >
        {{ loadError }}
      </p>

      <template v-else-if="context || specialists.length">
        <!-- Geselecteerde verwijzing -->
        <section v-if="context" class="mt-5 rounded-lg border border-slate-300 bg-white p-4">
          <div class="flex items-start justify-between gap-4">
            <h2 class="text-lg font-bold">{{ context.specialtyName }}</h2>
            <span class="shrink-0 text-sm">{{ t.selected }}</span>
          </div>
          <p class="mt-3 text-sm">{{ referredLine }}</p>
        </section>

        <!-- Specialist kiezen -->
        <section class="mt-6">
          <label for="specialist" class="block text-lg font-bold">{{ t.specialistsLabel }}</label>
          <p v-if="!specialists.length" class="mt-2 text-sm">{{ t.noSpecialists }}</p>
          <select
            v-else
            id="specialist"
            v-model="selectedSpecialistId"
            class="mt-2 w-full max-w-xs rounded-md border border-slate-300 bg-white px-3 py-2 text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
          >
            <option :value="null" disabled>{{ t.specialistPlaceholder }}</option>
            <option v-for="s in specialists" :key="s.specialistId" :value="s.specialistId">
              {{ s.fullName }}
            </option>
          </select>
        </section>

        <!-- Weekschema -->
        <section v-if="selectedSpecialistId" class="mt-6" aria-live="polite">
          <h3 class="text-sm">{{ t.availableTimes.replace('{name}', selectedSpecialistName) }}</h3>

          <div class="mt-5 flex items-center justify-between text-sm">
            <button
              type="button"
              :disabled="!canGoPrevious || loadingSchedule"
              class="inline-flex items-center gap-1 rounded px-1 py-1 enabled:hover:underline disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
              @click="changeWeek(-1)"
            >
              <ChevronLeft class="h-4 w-4" aria-hidden="true" />{{ t.previousWeek }}
            </button>
            <span class="font-medium">{{ weekLabel }}</span>
            <button
              type="button"
              :disabled="!canGoNext || loadingSchedule"
              class="inline-flex items-center gap-1 rounded px-1 py-1 enabled:hover:underline disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
              @click="changeWeek(1)"
            >
              {{ t.nextWeek }}<ChevronRight class="h-4 w-4" aria-hidden="true" />
            </button>
          </div>

          <p
            v-if="scheduleError"
            role="alert"
            class="mt-4 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
          >
            {{ scheduleError }}
          </p>
          <p v-else-if="loadingSchedule && !days.length" class="mt-4 text-sm">{{ t.loading }}</p>
          <p v-else-if="!loadingSchedule && !days.length" class="mt-4 text-sm">{{ t.closedWeek }}</p>

          <!-- Per open dag een eigen kolom met scrollbare lijst -->
          <div
            v-else
            class="mt-4 grid grid-cols-[repeat(auto-fit,minmax(9rem,1fr))] gap-3 transition-opacity"
            :class="{ 'opacity-60': loadingSchedule }"
          >
            <section
              v-for="day in days"
              :key="day.date"
              class="rounded-lg border border-slate-300 bg-white p-3"
            >
              <h4 class="text-center font-bold">{{ dayLabel(day.date) }}</h4>

              <ul v-if="day.slots.length" class="mt-3 flex max-h-64 flex-col gap-2 overflow-y-auto pr-1">
                <li v-for="slot in day.slots" :key="slotKey(slot)">
                  <button
                    type="button"
                    :aria-pressed="selectedSlot && slotKey(selectedSlot) === slotKey(slot)"
                    class="flex w-full items-center justify-center gap-1.5 rounded-md border px-2 py-1.5 text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-1"
                    :class="
                      selectedSlot && slotKey(selectedSlot) === slotKey(slot)
                        ? 'border-[#12356b] bg-[#12356b] text-white'
                        : 'border-slate-400 bg-white hover:bg-[#eaf3fc]'
                    "
                    @click="selectSlot(slot)"
                  >
                    <Check
                      v-if="selectedSlot && slotKey(selectedSlot) === slotKey(slot)"
                      class="h-4 w-4"
                      aria-hidden="true"
                    />
                    {{ timeLabel(slot) }}
                  </button>
                </li>
              </ul>
              <p v-else class="mt-3 text-center text-sm">{{ t.noTimesForDay }}</p>
            </section>
          </div>
        </section>

        <!-- Acties -->
        <div class="mt-10 grid grid-cols-1 gap-3 sm:grid-cols-[1fr_2fr]">
          <button
            type="button"
            class="rounded-md border border-slate-400 bg-white px-4 py-2.5 text-lg font-bold hover:bg-[#eaf3fc] focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b]"
            @click="cancel"
          >
            {{ t.cancel }}
          </button>
          <button
            type="button"
            :disabled="!selectedSlot"
            class="rounded-md bg-[#12356b] px-4 py-2.5 text-lg font-bold text-white enabled:hover:bg-[#0d2a56] disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#12356b] focus-visible:ring-offset-2"
            @click="planAppointment"
          >
            {{ t.plan }}
          </button>
        </div>
      </template>
    </div>
  </main>
</template>