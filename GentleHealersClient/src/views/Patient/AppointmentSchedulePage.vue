<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'
import {
  mondayOf,
  addDays,
  toDateParam,
  weeksBetween,
} from '@/features/patients/utils/scheduleHelpers'
import ReferralSummary from '@/components/schedule/ReferralSummary.vue'
import SpecialistSelect from '@/components/schedule/SpecialistSelect.vue'
import WeekNavigator from '@/components/schedule/WeekNavigator.vue'
import DayColumn from '@/components/schedule/DayColumn.vue'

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
const currentMonday = mondayOf(new Date())
const weekStart = ref(currentMonday)
const days = ref([]) // [{ date, slots: [{ start, end }] | string[] }]
const selectedSlot = ref(null)

const loadingContext = ref(true)
const loadingSchedule = ref(false)
const loadError = ref('')
const scheduleError = ref('')
let scheduleRequest = 0

// ---------- week navigation
const weeksAhead = computed(() => weeksBetween(currentMonday, weekStart.value))
const canGoPrevious = computed(() => weeksAhead.value > 0)
const canGoNext = computed(() => weeksAhead.value < MAX_WEEKS_AHEAD)

const selectedSpecialistName = computed(
  () => specialists.value.find((s) => s.specialistId === selectedSpecialistId.value)?.fullName ?? ''
)

const weekLabel = computed(() => {
  const first = days.value.length ? new Date(days.value[0].date) : weekStart.value
  const last = days.value.length
    ? new Date(days.value[days.value.length - 1].date)
    : addDays(weekStart.value, 6)
  const full = { day: 'numeric', month: 'long', year: 'numeric' }
  if (first.getMonth() === last.getMonth() && first.getFullYear() === last.getFullYear()) {
    return `${first.getDate()} - ${last.toLocaleDateString('nl-NL', full)}`
  }
  return `${first.toLocaleDateString('nl-NL', full)} - ${last.toLocaleDateString('nl-NL', full)}`
})

// ---------- data loading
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

  // Ignore responses of outdated requests (fast week/specialist switching)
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

// ---------- actions
function changeWeek(offset) {
  const nextWeek = addDays(weekStart.value, offset * 7)
  const nextWeeksAhead = weeksBetween(currentMonday, nextWeek)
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
  // TODO: im gonna make a really cool appointment plan function trust me.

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

      <p v-if="loadingContext" role="status" class="mt-6 text-sm">{{ t.loading }}</p>
      <p
        v-else-if="loadError"
        role="alert"
        class="mt-6 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
      >
        {{ loadError }}
      </p>

      <template v-else-if="context || specialists.length">
        <ReferralSummary v-if="context" :context="context" />

        <SpecialistSelect v-model="selectedSpecialistId" :specialists="specialists" />

        <!-- Week schedule -->
        <section v-if="selectedSpecialistId" class="mt-6">
          <h3 class="text-sm">{{ t.availableTimes.replace('{name}', selectedSpecialistName) }}</h3>

          <WeekNavigator
            :week-label="weekLabel"
            :can-go-previous="canGoPrevious"
            :can-go-next="canGoNext"
            :disabled="loadingSchedule"
            @change="changeWeek"
          />

          <p
            v-if="scheduleError"
            role="alert"
            class="mt-4 rounded-lg border border-red-300 bg-red-50 p-3 text-sm text-red-800"
          >
            {{ scheduleError }}
          </p>
          <p v-else-if="loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.loading }}
          </p>
          <p v-else-if="!loadingSchedule && !days.length" role="status" class="mt-4 text-sm">
            {{ t.closedWeek }}
          </p>

          <!-- One column per open day -->
          <div
            v-else
            :aria-busy="loadingSchedule"
            class="mt-4 grid grid-cols-[repeat(auto-fit,minmax(9rem,1fr))] gap-3 transition-opacity"
            :class="{ 'opacity-60': loadingSchedule }"
          >
            <DayColumn
              v-for="day in days"
              :key="day.date"
              :day="day"
              :selected-slot="selectedSlot"
              @select="selectSlot"
            />
          </div>
        </section>

        <!-- Actions -->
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