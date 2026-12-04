<script setup>
import { computed, onMounted, ref } from 'vue'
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

async function load() {
  loadError.value = ''
  try {
    appointments.value = props.patientId
      ? await appointmentService.getForPatient(props.patientId)
      : await appointmentService.getMine()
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

function reschedule(appointment) {
  // Navigate to fake/placeholder reschedule page (or existing route if available)
  router.push({
    path: `/afspraken/${appointment.id}/wijzigen`,
    query: { rescheduleOf: appointment.id },
  })
}

onMounted(load)
</script>

<template>
  <main class="mx-auto max-w-4xl space-y-6 p-4 sm:p-6">
    <!-- Header matching design -->
    <header class="flex items-start justify-between gap-4">
      <div class="space-y-1">
        <h1 class="text-2xl font-bold text-blue-950">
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

    <p v-if="loading" role="status" class="text-slate-600">{{ t.loading }}</p>

    <div v-else-if="loadError" role="alert" class="rounded-md bg-rose-50 p-3 text-rose-900">
      <p>{{ loadError }}</p>
      <button type="button" class="mt-2 text-sm font-medium underline" @click="load">
        {{ t.errors.retry }}
      </button>
    </div>

    <template v-else>
      <!-- Tabs: Toekomstig / Verleden -->
      <div class="border-b border-slate-300">
        <nav class="-mb-px flex gap-8" aria-label="Afspraken filter">
          <button
            type="button"
            class="border-b-2 pb-2 text-base transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-900"
            :class="
              activeTab === 'upcoming'
                ? 'border-blue-950 font-bold text-blue-950'
                : 'border-transparent font-normal text-blue-950/80 hover:text-blue-950'
            "
            :aria-selected="activeTab === 'upcoming'"
            @click="activeTab = 'upcoming'"
          >
            Toekomstig
          </button>

          <button
            type="button"
            class="border-b-2 pb-2 text-base transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-900"
            :class="
              activeTab === 'history'
                ? 'border-blue-950 font-bold text-blue-950'
                : 'border-transparent font-normal text-blue-950/80 hover:text-blue-950'
            "
            :aria-selected="activeTab === 'history'"
            @click="activeTab = 'history'"
          >
            Verleden
          </button>
        </nav>
      </div>

      <!-- Scrollable Tab Panel: Toekomstig -->
      <section
        v-if="activeTab === 'upcoming'"
        aria-label="Toekomstige afspraken"
        class="max-h-[65vh] space-y-4 overflow-y-auto pr-1"
      >
        <p v-if="!upcoming.length" class="text-slate-600">
          {{ patientId ? t.patientPage.emptyUpcomingStaff : t.patientPage.emptyUpcoming }}
        </p>
        <AppointmentCard
          v-for="a in upcoming"
          :key="a.id"
          :appointment="a"
          :viewer-role="viewerRole"
          :is-upcoming="true"
          :show-actions="true"
          @cancel="askCancel"
          @reschedule="reschedule"
          @change-status="askStatus"
        />
      </section>

      <!-- Scrollable Tab Panel: Verleden -->
      <section
        v-else
        aria-label="Eerdere afspraken"
        class="max-h-[65vh] space-y-4 overflow-y-auto pr-1"
      >
        <p v-if="!history.length" class="text-slate-600">{{ t.patientPage.emptyHistory }}</p>
        <AppointmentCard
          v-for="a in history"
          :key="a.id"
          :appointment="a"
          :viewer-role="viewerRole"
          :is-upcoming="false"
          @change-status="askStatus"
        />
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