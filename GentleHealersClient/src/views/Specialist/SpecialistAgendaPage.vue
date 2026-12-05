<script setup>
import { computed, nextTick, ref, watch } from 'vue'
import { ChevronLeft, ChevronRight, CircleSlash } from 'lucide-vue-next'
import nl from '@/features/appointments/nl.json'
import { appointmentService } from '@/features/appointments/appointmentService'
import { useAppointmentActions } from '@/features/appointments/useAppointmentActions'
import {
  addDays,
  formatDate,
  formatRange,
  sameDay,
  startOfWeek,
} from '@/features/appointments/appointmentFormat'
import AppointmentCard from '@/components/appointments/AppointmentCard.vue'
import CancelAppointmentDialog from '@/components/appointments/CancelAppointmentDialog.vue'
import ChangeStatusDialog from '@/components/appointments/ChangeStatusDialog.vue'

const t = nl.appointments

const weekdayLong = new Intl.DateTimeFormat('nl-NL', { weekday: 'long' })
const dayMonthShort = new Intl.DateTimeFormat('nl-NL', { day: 'numeric', month: 'short' })
const dayMonthLong = new Intl.DateTimeFormat('nl-NL', { day: 'numeric', month: 'long' })
const dayMonthYear = new Intl.DateTimeFormat('nl-NL', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
})
const capitalize = (s) => s.charAt(0).toUpperCase() + s.slice(1)

// ISO 8601 week number (weeks start on Monday, week 1 contains the first Thursday)
function isoWeek(date) {
  const d = new Date(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()))
  d.setUTCDate(d.getUTCDate() + 4 - (d.getUTCDay() || 7))
  const yearStart = new Date(Date.UTC(d.getUTCFullYear(), 0, 1))
  return Math.ceil(((d - yearStart) / 86400000 + 1) / 7)
}

const weekStart = ref(startOfWeek(new Date()))
// Index 0-6 (Monday-Sunday) of the day tab that is selected; starts on today
const selectedIndex = ref((new Date().getDay() + 6) % 7)
const appointments = ref([])
const unavailability = ref([])
const loading = ref(true)
const loadError = ref('')

async function load() {
  loadError.value = ''
  try {
    const data = await appointmentService.getAgenda(weekStart.value, addDays(weekStart.value, 7))
    appointments.value = data.appointments ?? []
    unavailability.value = data.unavailability ?? []
  } catch {
    loadError.value = t.errors.load
  } finally {
    loading.value = false
  }
}

const {
  cancelTarget,
  statusTarget,
  busy,
  actionError,
  askCancel,
  askStatus,
  closeDialogs,
  confirmCancel,
  confirmStatus,
} = useAppointmentActions(load)

watch(
  weekStart,
  () => {
    loading.value = true
    load()
  },
  { immediate: true },
)

const weekLabel = computed(() =>
  t.agendaPage.weekLabel
    .replace('{number}', isoWeek(weekStart.value))
    .replace('{from}', dayMonthLong.format(weekStart.value))
    .replace('{to}', dayMonthYear.format(addDays(weekStart.value, 6))),
)

// One entry per weekday with appointments and unavailability merged and sorted by start time
const days = computed(() =>
  Array.from({ length: 7 }, (_, i) => {
    const date = addDays(weekStart.value, i)
    const dayEnd = addDays(date, 1)

    const items = [
      ...appointments.value
        .filter((a) => sameDay(new Date(a.startTime), date))
        .map((a) => ({ kind: 'appointment', key: `a-${a.id}`, start: a.startTime, data: a })),
      ...unavailability.value
        .filter((u) => new Date(u.fromTime) < dayEnd && new Date(u.toTime) > date)
        .map((u) => ({ kind: 'unavailable', key: `u-${u.id}-${i}`, start: u.fromTime, data: u })),
    ].sort((a, b) => new Date(a.start) - new Date(b.start))

    return { date, items, isToday: sameDay(date, new Date()) }
  }),
)

const selectedDay = computed(() => days.value[selectedIndex.value])
const dayHeading = computed(
  () =>
    `${capitalize(weekdayLong.format(selectedDay.value.date))} ${dayMonthLong.format(selectedDay.value.date)}`,
)

function unavailableLabel(u) {
  return sameDay(new Date(u.fromTime), new Date(u.toTime))
    ? formatRange(u.fromTime, u.toTime)
    : `${formatDate(u.fromTime)} – ${formatDate(u.toTime)}`
}

const previousWeek = () => (weekStart.value = addDays(weekStart.value, -7))
const nextWeek = () => (weekStart.value = addDays(weekStart.value, 7))

// ARIA tabs pattern: arrow keys move between days, Home/End jump to Monday/Sunday
function onTabKeydown(event, index) {
  const targets = {
    ArrowRight: index === 6 ? 0 : index + 1,
    ArrowLeft: index === 0 ? 6 : index - 1,
    Home: 0,
    End: 6,
  }
  if (!(event.key in targets)) return
  event.preventDefault()
  selectedIndex.value = targets[event.key]
  nextTick(() => document.getElementById(`day-tab-${selectedIndex.value}`)?.focus())
}

const arrowBtn =
  'rounded-md p-1.5 text-blue-950 hover:bg-blue-100 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700'
</script>

<template>
  <main class="mx-auto max-w-3xl space-y-4 p-4 text-blue-950 sm:p-6">
    <header>
      <h1 class="text-2xl font-bold">{{ t.agendaPage.title }}</h1>
      <!-- aria-atomic makes the screen reader read the whole week label when it changes -->
      <p class="mt-1 text-sm" aria-live="polite" aria-atomic="true">{{ weekLabel }}</p>
    </header>

    <div class="flex items-center gap-1">
      <button type="button" :class="arrowBtn" :aria-label="t.agendaPage.previousWeek" @click="previousWeek">
        <ChevronLeft class="size-5" aria-hidden="true" />
      </button>

      <div
        role="tablist"
        :aria-label="t.agendaPage.daysLabel"
        class="flex flex-1 overflow-x-auto border-b border-slate-300"
      >
        <button
          v-for="(day, index) in days"
          :id="`day-tab-${index}`"
          :key="index"
          type="button"
          role="tab"
          :aria-selected="selectedIndex === index"
          aria-controls="day-panel"
          :tabindex="selectedIndex === index ? 0 : -1"
          class="-mb-px flex flex-1 shrink-0 flex-col items-center border-b-[3px] px-3 pb-1 text-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700"
          :class="selectedIndex === index ? 'border-blue-900 font-bold' : 'border-transparent'"
          @click="selectedIndex = index"
          @keydown="onTabKeydown($event, index)"
        >
          <span>
            {{ day.isToday ? t.agendaPage.today : capitalize(weekdayLong.format(day.date)) }}
            <span v-if="day.isToday" class="sr-only">({{ weekdayLong.format(day.date) }})</span>
          </span>
          <span class="text-xs font-normal italic text-slate-700">
            {{ dayMonthShort.format(day.date) }}
          </span>
        </button>
      </div>

      <button type="button" :class="arrowBtn" :aria-label="t.agendaPage.nextWeek" @click="nextWeek">
        <ChevronRight class="size-5" aria-hidden="true" />
      </button>
    </div>

    <section
      id="day-panel"
      role="tabpanel"
      :aria-labelledby="`day-tab-${selectedIndex}`"
      class="space-y-3"
    >
      <h2 class="text-lg font-bold">{{ dayHeading }}</h2>

      <p v-if="loading" role="status" class="text-slate-700">{{ t.loading }}</p>

      <div v-else-if="loadError" role="alert" class="rounded-md bg-rose-50 p-3 text-rose-900">
        <p>{{ loadError }}</p>
        <button type="button" class="mt-2 text-sm font-medium underline" @click="load">
          {{ t.errors.retry }}
        </button>
      </div>

      <template v-else>
        <p v-if="!selectedDay.items.length" class="text-sm">
          {{ selectedDay.isToday ? t.agendaPage.emptyToday : t.agendaPage.emptyDay }}
        </p>

        <!-- The list scrolls when there are many items; tabindex lets keyboard users scroll it -->
        <ul
          v-else
          role="list"
          tabindex="0"
          :aria-label="dayHeading"
          class="max-h-[32rem] space-y-3 overflow-y-auto p-1 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700"
        >
          <li v-for="item in selectedDay.items" :key="item.key">
            <AppointmentCard
              v-if="item.kind === 'appointment'"
              :appointment="item.data"
              viewer-role="specialist"
              :show-date="false"
              @cancel="askCancel"
              @change-status="askStatus"
            />

            <div
              v-else
              class="flex items-center gap-2 rounded-lg border border-dashed border-slate-300 bg-slate-50 p-3 text-sm"
            >
              <CircleSlash class="size-4 shrink-0 text-slate-500" aria-hidden="true" />
              <p>
                <span class="font-medium">{{ t.agendaPage.unavailable }}: </span>
                <span>{{ unavailableLabel(item.data) }}</span>
                <span v-if="item.data.reason" class="text-slate-700">({{ item.data.reason }})</span>
              </p>
            </div>
          </li>
        </ul>
      </template>
    </section>

    <CancelAppointmentDialog
      :appointment="cancelTarget"
      viewer-role="specialist"
      :busy="busy"
      :error="actionError"
      @confirm="confirmCancel"
      @close="closeDialogs"
    />
    <ChangeStatusDialog
      :appointment="statusTarget"
      :busy="busy"
      :error="actionError"
      @confirm="confirmStatus"
      @close="closeDialogs"
    />
  </main>
</template>