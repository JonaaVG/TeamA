<script setup>
import { ref, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { CalendarDays, ExternalLink } from 'lucide-vue-next'
import nl from '@/features/specialists/nl.json'
import { useToast } from '@/features/shared/useToast'
import {
  getGoogleCalendarStatus,
  startGoogleCalendarConnect,
} from '@/services/googleCalendarApi.js'

const t = nl.googleCalendar
const route = useRoute()
const router = useRouter()
const { showToast } = useToast()

const status = ref(null)
const loading = ref(true)
const error = ref('')
const notice = ref(null) // { type: 'success' | 'error', text }

async function loadStatus() {
  try {
    status.value = await getGoogleCalendarStatus()

    // The connection is no longer working: tell the specialist right away
    if (status.value.needsReconnect) {
      showToast(t.expiredWarning, 'warning', 15000)
    }
  } catch {
    error.value = t.loadError
  } finally {
    loading.value = false
  }
}

async function connect() {
  try {
    window.location.href = await startGoogleCalendarConnect()
  } catch {
    notice.value = { type: 'error', text: t.messages.failed }
  }
}

onMounted(async () => {
  // Resultaat van de callback (AC 5.9.1 en 5.9.2)
  const result = route.query.googleCalendar
  if (result && t.messages[result]) {
    notice.value = {
      type: result === 'connected' ? 'success' : 'error',
      text: t.messages[result],
    }
    router.replace({ query: {} })
  }
  await loadStatus()
})
</script>

<template>
  <div class="mx-auto max-w-xl p-6">
    <div class="flex items-center gap-3">
      <CalendarDays class="h-6 w-6 text-slate-700" />
      <h1 class="text-2xl font-semibold text-slate-900">{{ t.title }}</h1>
    </div>
    <p class="mt-3 text-slate-600">{{ t.description }}</p>

    <p
      v-if="notice"
      :class="[
        'mt-4 rounded-md border px-4 py-3 text-sm',
        notice.type === 'success'
          ? 'border-green-200 bg-green-50 text-green-800'
          : 'border-red-200 bg-red-50 text-red-800',
      ]"
    >
      {{ notice.text }}
    </p>

    <div class="mt-6 rounded-lg border border-slate-200 bg-white p-5">
      <p v-if="loading" class="text-slate-500">{{ t.loading }}</p>
      <p v-else-if="error" class="text-red-700">{{ error }}</p>

      <template v-else>
        <p class="font-medium text-slate-900">
          <template v-if="status.isConnected">{{ t.status.connected }}</template>
          <template v-else-if="status.needsReconnect">{{ t.status.needsReconnect }}</template>
          <template v-else>{{ t.status.notConnected }}</template>
        </p>
        <div v-if="status.isConnected" class="mt-3">
          <a
            href="https://myaccount.google.com/permissions"
            target="_blank"
            rel="noopener noreferrer"
            class="inline-flex items-center gap-1.5 text-sm text-slate-600 underline hover:text-slate-900"
          >
            {{ t.disconnectLink }}
            <ExternalLink class="h-3.5 w-3.5" />
          </a>
        </div>
        <button
          v-if="!status.isConnected"
          type="button"
          class="mt-4 rounded-md bg-slate-900 px-4 py-2 text-sm font-medium text-white hover:bg-slate-700"
          @click="connect"
        >
          {{ status.needsReconnect ? t.reconnectButton : t.connectButton }}
        </button>
      </template>
    </div>
  </div>
</template>