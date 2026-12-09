<template>
  <div class="p-6">
    <h1 id="page-title" tabindex="-1" class="mb-2 text-2xl font-bold text-blue-950">
      {{ t.title }}
    </h1>
    <p class="mb-6 text-slate-600">{{ t.intro }}</p>

    <!-- Live region for success messages -->
    <div role="status" aria-live="polite" aria-atomic="true">
      <p v-if="isLoading" class="text-slate-500">{{ t.loading }}</p>
      <p v-else-if="!loadError && !accounts.length" class="text-slate-500">{{ t.empty }}</p>
      <p v-if="feedback.type === 'success'" class="mb-4 text-green-800">{{ feedback.text }}</p>
    </div>
    <div role="alert" aria-atomic="true">
      <p v-if="feedback.type === 'error'" class="mb-4 text-red-700">{{ feedback.text }}</p>
      <p v-if="loadError" class="mb-4 text-red-700">{{ loadError }}</p>
    </div>
    <p v-if="isLoading" class="text-slate-500">{{ t.loading }}</p>

    <p v-else-if="!loadError && !accounts.length" class="text-slate-500">{{ t.empty }}</p>

    <div v-else-if="accounts.length" class="overflow-x-auto rounded-lg border border-slate-300 bg-white">
      <table class="w-full text-left text-sm">
        <caption class="sr-only">{{ t.tableCaption }}</caption>
        <thead class="bg-blue-50 text-blue-950">
          <tr>
            <th scope="col" class="p-3 font-bold">{{ t.columns.name }}</th>
            <th scope="col" class="p-3 font-bold">{{ t.columns.email }}</th>
            <th scope="col" class="p-3 font-bold">{{ t.columns.role }}</th>
            <th scope="col" class="p-3 font-bold">{{ t.columns.createdAt }}</th>
            <th scope="col" class="p-3 font-bold">{{ t.columns.lastSent }}</th>
            <th scope="col" class="p-3 font-bold">{{ t.columns.actions }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="a in accounts" :key="a.userId" class="border-t border-slate-200">
            <th scope="row" class="p-3 font-bold text-blue-950">{{ a.firstName }} {{ a.lastName }}</th>
            <td class="p-3 text-slate-700">{{ a.email }}</td>
            <td class="p-3 text-slate-700">{{ t.roles[a.roleName] ?? a.roleName }}</td>
            <td class="p-3 text-slate-700">{{ formatDate(a.createdAt) }}</td>
            <td class="p-3 text-slate-700">
              {{ a.lastActivationSentAt ? formatDate(a.lastActivationSentAt) : t.never }}
            </td>
            <td class="p-3">
              <button type="button" :aria-disabled="isSending(a.userId)" :aria-label="getResendAriaLabel(a)" class="inline-flex items-center gap-2 rounded-lg bg-blue-950 px-3 py-2 text-sm font-bold text-white hover:bg-blue-900
         focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950
         aria-disabled:cursor-not-allowed aria-disabled:opacity-50" @click="resend(a)">
                <MailPlus class="size-4" aria-hidden="true" />
                <!-- No aria-hidden here: the visible text must be part of the accessible name -->
                <span>{{ isSending(a.userId) ? t.resending : t.resend }}</span>
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<script setup>
import { ref, onMounted, nextTick } from 'vue'
import { MailPlus } from 'lucide-vue-next'
import api from '@/services/api'
import nl from '@/features/accountActivation/nl.json'

const t = nl.activationPage

const accounts = ref([])
const isLoading = ref(false)
const loadError = ref('')
const feedback = ref({ type: '', text: '' })
// User ids that are currently being sent, to prevent double clicks per row
const sendingIds = ref([])

const isSending = (userId) => sendingIds.value.includes(userId)

const formatDate = (value) =>
  new Date(value).toLocaleString('nl-NL', { dateStyle: 'short', timeStyle: 'short' })

  const restoreFocusIfLost = async () => {
  await nextTick()
  if (document.activeElement === document.body) {
    document.getElementById('page-title')?.focus()
  }
}
const getResendAriaLabel = (account) => {
  const name = `${account.firstName} ${account.lastName}`.trim()
  return isSending(account.userId)
    ? `${t.resending} ${name}`
    : t.resendAriaLabel.replace('{name}', name).replace('{email}', account.email)
}


const fetchAccounts = async ({ silent = false } = {}) => {
  if (!silent) isLoading.value = true
  loadError.value = ''
  try {
    const response = await api.get('/account-activation/pending')
    accounts.value = response.data
  } catch (error) {
    // Keep the old list on a silent refresh, so a successful resend does not wipe the page
    if (!silent) accounts.value = []
    loadError.value = t.errors.load
  } finally {
    isLoading.value = false
  }
}

const resend = async (account) => {
  if (isSending(account.userId)) return

  sendingIds.value.push(account.userId)
  feedback.value = { type: '', text: '' }

  try {
    await api.post(`/account-activation/${account.userId}/resend`)
    feedback.value = { type: 'success', text: t.success.replace('{email}', account.email) }
    await fetchAccounts({ silent: true })
  } catch (error) {
    const status = error.response?.status
    if (status === 409) {
      feedback.value = { type: 'error', text: t.errors.alreadyActive }
      await fetchAccounts({ silent: true })
      await restoreFocusIfLost()
    } else if (status === 403) {
      feedback.value = { type: 'error', text: t.errors.forbidden }
    } else if (status === 502) {
      feedback.value = { type: 'error', text: t.errors.emailFailed }
    } else {
      feedback.value = { type: 'error', text: t.errors.generic }
    }
  } finally {
    sendingIds.value = sendingIds.value.filter((id) => id !== account.userId)
  }
}

onMounted(() => {
  fetchAccounts()
})
</script>