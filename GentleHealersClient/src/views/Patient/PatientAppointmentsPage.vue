<script setup>
import { computed, nextTick, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ArrowLeft } from 'lucide-vue-next'
import nl from '@/features/appointments/nl.json'
import { appointmentService } from '@/features/appointments/appointmentService'
import { useAppointmentActions } from '@/features/appointments/useAppointmentActions'
import AppointmentCard from '@/components/appointments/AppointmentCard.vue'
import CancelAppointmentDialog from '@/components/appointments/CancelAppointmentDialog.vue'
import ChangeStatusDialog from '@/components/appointments/ChangeStatusDialog.vue'

const t = nl.appointments

// Set by the route /patienten/:patientId/afspraken (administrative staff).
// Without it the patient sees their own appointments (route /afspraken).
const props = defineProps({
  patientId: { type: String, default: null },
})

const router = useRouter()
const viewerRole = computed(() => (props.patientId ? 'admin' : 'patient'))

// Tab state: 'upcoming' (Toekomstig) or 'history' (Verleden)
const activeTab = ref('upcoming')

const appointments = ref([])
const loading = ref(true)
const loadError = ref('')

// Text for the always-present live region, so screen readers announce changes
const liveMessage = ref('')

async function load() {
  loadError.value = ''
  liveMessage.value = t.loading
  try {
    appointments.value = props.patientId
      ? await appointmentService.getForPatient(props.patientId)
      : await appointmentService.getMine()
  } catch {
    loadError.value = t.errors.load
  } finally {
    loading.value = false
    if (!loadError.value) {
      // Wait for the render so the live region picks up the change
      await nextTick()
      announceTab()
    }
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

async function handleCancelledOrConfirmed(payload) {
  // For non-patient roles, run confirmCancel first
  if (!payload?.appointment) {
    await confirmCancel(payload)
    if (actionError.value) return
  }

  closeDialogs()
  await load()
}

// Future appointments that are still active, soonest first
const upcoming = computed(() => {
  const now = Date.now()
  return appointments.value
    .filter((a) => new Date(a.startTime) >= now && a.status !== 'Cancelled')
    .sort((a, b) => new Date(a.startTime) - new Date(b.startTime))
})

// Everything else (past or cancelled), most recent first
const history = computed(() => {
  const upcomingIds = new Set(upcoming.value.map((a) => a.id))
  return appointments.value
    .filter((a) => !upcomingIds.has(a.id))
    .sort((a, b) => new Date(b.startTime) - new Date(a.startTime))
})

// "geen afspraken", "1 afspraak", "3 afspraken"
function countText(count) {
  if (count === 0) return 'geen afspraken'
  return `${count} ${count === 1 ? 'afspraak' : 'afspraken'}`
}

const tabs = computed(() => [
  { id: 'upcoming', label: 'Toekomstig', count: upcoming.value.length },
  { id: 'history', label: 'Verleden', count: history.value.length },
])

const visibleAppointments = computed(() =>
  activeTab.value === 'upcoming' ? upcoming.value : history.value,
)

const panelTitle = computed(() =>
  activeTab.value === 'upcoming' ? t.patientPage.upcoming : t.patientPage.history,
)

const emptyText = computed(() => {
  if (activeTab.value === 'history') return t.patientPage.emptyHistory
  return props.patientId ? t.patientPage.emptyUpcomingStaff : t.patientPage.emptyUpcoming
})

// Accessible name of the panel: includes the empty message, so it is read when the panel gets focus
const panelLabel = computed(() =>
  visibleAppointments.value.length ? '' : `${panelTitle.value}. ${emptyText.value}`,
)

// Announce the result of a tab switch (or the first load), including the empty state
function announceTab() {
  liveMessage.value = visibleAppointments.value.length
    ? `${panelTitle.value}: ${countText(visibleAppointments.value.length)}`
    : emptyText.value
}

function selectTab(id) {
  activeTab.value = id
  announceTab()
}

// Arrow keys, Home and End move between tabs (roving tabindex)
async function onTabKeydown(event) {
  const ids = tabs.value.map((tab) => tab.id)
  const index = ids.indexOf(activeTab.value)
  let next = null

  if (event.key === 'ArrowRight') next = ids[(index + 1) % ids.length]
  else if (event.key === 'ArrowLeft') next = ids[(index - 1 + ids.length) % ids.length]
  else if (event.key === 'Home') next = ids[0]
  else if (event.key === 'End') next = ids[ids.length - 1]

  if (!next) return
  event.preventDefault()
  selectTab(next)
  await nextTick()
  document.getElementById(`tab-${next}`)?.focus()
}

onMounted(load)
</script>

<template>
  <main class="mx-auto max-w-4xl space-y-6 p-4 sm:p-6">
    <!-- Always in the DOM, so changes are announced reliably -->
    <p class="sr-only" role="status" aria-live="polite">{{ liveMessage }}</p>

    <!-- Header matching design -->
    <header class="flex items-start justify-between gap-4">
      <div class="space-y-1">
        <h1 class="text-2xl font-bold text-blue-950" id="page-title" tabindex="-1">
          {{ patientId ? t.patientPage.titleForStaff : 'Afsprakenoverzicht' }}
        </h1>
        <p v-if="!patientId" class="text-sm text-blue-950">
          Bekijk uw afspraken.
        </p>
      </div>

      <button
        v-if="patientId"
        type="button"
        class="flex items-center gap-1.5 rounded-md border border-slate-300 px-3 py-1.5 text-sm font-medium text-slate-800 hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal-700"
        @click="router.back()"
      >
        <ArrowLeft class="size-4" aria-hidden="true" />
        {{ t.patientPage.back }}
      </button>
    </header>

    <!-- Not a live region itself: the live region above reads the loading text -->
    <p v-if="loading" class="text-slate-600">{{ t.loading }}</p>

    <div v-else-if="loadError" role="alert" class="rounded-md bg-rose-50 p-3 text-rose-900">
      <p>{{ loadError }}</p>
      <button type="button" class="mt-2 text-sm font-medium underline" @click="load">
        {{ t.errors.retry }}
      </button>
    </div>

    <template v-else>
      <!-- Tabs: Toekomstig / Verleden -->
      <div class="border-b border-slate-300">
        <div
          role="tablist"
          aria-label="Afspraken filter"
          class="-mb-px flex gap-8"
          @keydown="onTabKeydown"
        >
          <button
            v-for="tab in tabs"
            :id="`tab-${tab.id}`"
            :key="tab.id"
            type="button"
            role="tab"
            aria-controls="appointments-panel"
            :aria-selected="activeTab === tab.id"
            :tabindex="activeTab === tab.id ? 0 : -1"
            class="border-b-2 pb-2 text-base transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-900"
            :class="
              activeTab === tab.id
                ? 'border-blue-950 font-bold text-blue-950'
                : 'border-transparent font-normal text-blue-950/80 hover:text-blue-950'
            "
            @click="selectTab(tab.id)"
          >
            {{ tab.label }}
            <span class="sr-only">, {{ countText(tab.count) }}</span>
          </button>
        </div>
      </div>

      <!-- One panel for both tabs; focusable so the keyboard goes from tab to content -->
      <section
        id="appointments-panel"
        role="tabpanel"
        :aria-labelledby="panelLabel ? undefined : `tab-${activeTab}`"
        :aria-label="panelLabel || undefined"
        tabindex="0"
        class="space-y-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-900"
      >
        <h2 class="sr-only">{{ panelTitle }}</h2>

        <p v-if="!visibleAppointments.length" class="text-slate-600">{{ emptyText }}</p>

        <ul v-else class="space-y-4">
          <li v-for="a in visibleAppointments" :key="a.id">
            <AppointmentCard
              :appointment="a"
              :viewer-role="viewerRole"
              :show-actions="activeTab === 'upcoming'"
              @cancel="askCancel"
              @change-status="askStatus"
            />
          </li>
        </ul>
      </section>
    </template>

    <!-- Cancel dialog (triggers when askCancel sets cancelTarget) -->
    <CancelAppointmentDialog
      :appointment="cancelTarget"
      :viewer-role="viewerRole"
      :busy="busy"
      :error="actionError"
      @cancelled="handleCancelledOrConfirmed"
      @confirm="handleCancelledOrConfirmed"
      @close="closeDialogs"
    />

    <ChangeStatusDialog
      :appointment="statusTarget"
      :busy="busy"
      :error="actionError"
      @confirm="confirmStatus"
      @cancelled="handleCancelledOrConfirmed"
      @close="closeDialogs"
    />
  </main>
</template>