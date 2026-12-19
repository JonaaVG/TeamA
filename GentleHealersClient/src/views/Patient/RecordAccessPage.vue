<script setup>
import { ref, computed, onMounted } from 'vue'
import api from '@/services/api' // axios instance (baseURL '/api', JWT as Bearer)
import nl from '@/features/patients/nl.json'
import { useToast } from '@/features/shared/useToast.js'
const { showToast } = useToast()

const t = nl.recordAccess

// Overview of providers that currently have access (AC 3.3.3)
const accessList = ref([])
const loading = ref(false)
const loadError = ref('')

// Provider search for granting access (AC 3.3.2)
const searchTerm = ref('')
const searchResults = ref([])
const searching = ref(false)
const hasSearched = ref(false)
const grantingId = ref(null)

// Revoke confirmation (AC 3.3.4)
const revokeDialog = ref(null)
const providerToRevoke = ref(null)
const revoking = ref(false)

// Polite live region so screenreaders hear the result of an action
const statusMessage = ref('')

const dateFormatter = new Intl.DateTimeFormat('nl-NL', {
    day: 'numeric',
    month: 'long',
    year: 'numeric',
})

const formatDate = (iso) => dateFormatter.format(new Date(iso))
const roleLabel = (role) => t.roles[role] ?? role
const viaLabel = (via) => t.via[via] ?? via

// Hide providers that already have access from the search results
const availableResults = computed(() => {
    const withAccess = new Set(accessList.value.map((a) => a.userId))
    return searchResults.value.filter((p) => !withAccess.has(p.userId))
})

async function loadAccess() {
    loading.value = true
    loadError.value = ''
    try {
        const { data } = await api.get('/record-access')
        accessList.value = data
    } catch {
        loadError.value = t.errors.load
    } finally {
        loading.value = false
    }
}

async function searchProviders() {
    const term = searchTerm.value.trim()
    if (term.length < 2) {
        showToast(t.errors.searchTooShort, 'warning')
        return
    }
    searching.value = true
    try {
        const { data } = await api.get('/record-access/providers', {
            params: { search: term },
        })
        searchResults.value = data
        hasSearched.value = true
        statusMessage.value = t.search.resultCount.replace(
            '{count}',
            availableResults.value.length,
        )
    } catch {
        showToast(t.errors.search, 'warning')
    } finally {
        searching.value = false
    }
}

async function grantAccess(provider) {
    grantingId.value = provider.userId
    try {
        await api.post('/record-access', { userId: provider.userId })
        await loadAccess()
        const msg = t.grant.success.replace('{name}', provider.fullName)
        showToast(msg, 'success')
        statusMessage.value = msg
    } catch {
        showToast(t.errors.grant, 'warning')
    } finally {
        grantingId.value = null
    }
}

function openRevokeDialog(entry) {
    providerToRevoke.value = entry
    revokeDialog.value?.showModal() // native dialog: focus trap + Esc support
}

function closeRevokeDialog() {
    revokeDialog.value?.close()
    providerToRevoke.value = null
}

async function confirmRevoke() {
    if (!providerToRevoke.value) return
    revoking.value = true
    const { userId, fullName } = providerToRevoke.value
    try {
        const { data } = await api.delete(`/record-access/${userId}`)
        closeRevokeDialog()
        await loadAccess()
        const base = t.revoke.success.replace('{name}', fullName)
        const msg = data.cancelledAppointments > 0
            ? `${base} ${t.revoke.appointmentsCancelled.replace('{count}', data.cancelledAppointments)}`
            : base
        showToast(msg, 'success')
        statusMessage.value = msg
    } catch {
        showToast(t.errors.revoke, 'warning')
    } finally {
        revoking.value = false
    }
}

onMounted(loadAccess)
</script>

<template>
    <main class="mx-auto max-w-4xl space-y-10 p-6">
        <header>
            <h1 class="text-2xl font-semibold">{{ t.title }}</h1>
            <p class="mt-2 text-gray-700">{{ t.intro }}</p>
            <!-- AC 3.3.5: access stays until the patient revokes it -->
            <p class="mt-1 text-gray-700">{{ t.persistentNote }}</p>
        </header>

        <!-- Live region for screenreaders -->
        <p class="sr-only" role="status" aria-live="polite">{{ statusMessage }}</p>

        <!-- AC 3.3.3: overview of who has access -->
        <section aria-labelledby="access-overview-heading">
            <h2 id="access-overview-heading" class="text-xl font-semibold">
                {{ t.overview.heading }}
            </h2>

            <p v-if="loading" class="mt-3">{{ t.overview.loading }}</p>
            <p v-else-if="loadError" class="mt-3 text-red-700" role="alert">
                {{ loadError }}
            </p>
            <p v-else-if="accessList.length === 0" class="mt-3">
                {{ t.overview.empty }}
            </p>

            <div v-else class="mt-3 overflow-x-auto">
                <table class="w-full border-collapse text-left">
                    <caption class="sr-only">
                        {{ t.overview.caption }}
                    </caption>
                    <thead>
                        <tr class="border-b-2 border-gray-300">
                            <th scope="col" class="p-2">{{ t.overview.columns.name }}</th>
                            <th scope="col" class="p-2">{{ t.overview.columns.role }}</th>
                            <th scope="col" class="p-2">{{ t.overview.columns.since }}</th>
                            <th scope="col" class="p-2">{{ t.overview.columns.via }}</th>
                            <th scope="col" class="p-2">{{ t.overview.columns.action }}</th>
                        </tr>
                    </thead>
                    <tbody>
                        <tr v-for="entry in accessList" :key="entry.userId" class="border-b border-gray-200">
                            <th scope="row" class="p-2 font-medium">{{ entry.fullName }}</th>
                            <td class="p-2">{{ roleLabel(entry.role) }}</td>
                            <td class="p-2">
                                {{ entry.grantedAt ? formatDate(entry.grantedAt) : t.overview.noDate }}
                            </td>
                            <td class="p-2">{{ viaLabel(entry.grantedVia) }}</td>
                            <td class="p-2">
                                <!-- AC 3.3.4: revoke -->
                                <button v-if="entry.canRevoke" type="button"
                                    class="rounded border border-red-700 px-3 py-1 text-red-700 hover:bg-red-50 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-red-700"
                                    :aria-label="t.revoke.buttonLabel.replace('{name}', entry.fullName)"
                                    @click="openRevokeDialog(entry)">
                                    {{ t.revoke.button }}
                                </button>
                                <!-- AC 3.3.7: own GP practice cannot be revoked -->
                                <span v-else>{{ t.overview.alwaysAccess }}</span>
                            </td>
                        </tr>
                    </tbody>
                </table>
            </div>
        </section>

        <!-- AC 3.3.2: grant access -->
        <section aria-labelledby="grant-heading">
            <h2 id="grant-heading" class="text-xl font-semibold">
                {{ t.grant.heading }}
            </h2>
            <p class="mt-1 text-gray-700">{{ t.grant.description }}</p>

            <form class="mt-3 flex flex-wrap items-end gap-3" @submit.prevent="searchProviders">
                <div class="flex flex-col">
                    <label for="provider-search" class="font-medium">
                        {{ t.search.label }}
                    </label>
                    <input id="provider-search" v-model="searchTerm" type="search" autocomplete="off"
                        class="rounded border border-gray-400 px-3 py-2 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-blue-700" />
                </div>
                <button type="submit"
                    class="rounded bg-blue-700 px-4 py-2 text-white hover:bg-blue-800 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-blue-700 disabled:opacity-60"
                    :disabled="searching">
                    {{ searching ? t.search.searching : t.search.button }}
                </button>
            </form>

            <p v-if="hasSearched && availableResults.length === 0" class="mt-3">
                {{ t.search.noResults }}
            </p>

            <ul v-if="availableResults.length" class="mt-3 divide-y divide-gray-200 rounded border border-gray-200">
                <li v-for="provider in availableResults" :key="provider.userId"
                    class="flex items-center justify-between gap-3 p-3">
                    <div>
                        <p class="font-medium">{{ provider.fullName }}</p>
                        <p class="text-sm text-gray-700">
                            {{ roleLabel(provider.role) }}
                            <span v-if="provider.specialtyName"> · {{ provider.specialtyName }}</span>
                        </p>
                    </div>
                    <button type="button"
                        class="rounded bg-blue-700 px-3 py-1 text-white hover:bg-blue-800 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-blue-700 disabled:opacity-60"
                        :disabled="grantingId === provider.userId"
                        :aria-label="t.grant.buttonLabel.replace('{name}', provider.fullName)"
                        @click="grantAccess(provider)">
                        {{ t.grant.button }}
                    </button>
                </li>
            </ul>
        </section>

        <!-- Revoke confirmation dialog -->
        <dialog ref="revokeDialog" class="rounded p-6 backdrop:bg-black/40" aria-labelledby="revoke-title"
            aria-describedby="revoke-description" @cancel="providerToRevoke = null">
            <h2 id="revoke-title" class="text-lg font-semibold">
                {{ t.revoke.dialogTitle }}
            </h2>
            <p id="revoke-description" class="mt-2 max-w-md">
                {{ t.revoke.dialogText.replace('{name}', providerToRevoke?.fullName ?? '') }}
            </p>
            <p v-if="providerToRevoke?.openAppointmentCount > 0" class="mt-2 max-w-md font-medium text-red-700">
                {{
                    (providerToRevoke.openAppointmentCount === 1
                        ? t.revoke.appointmentsWarningOne
                        : t.revoke.appointmentsWarningMany
                    ).replace('{count}', providerToRevoke.openAppointmentCount)
                }}
            </p>
            <div class="mt-4 flex justify-end gap-3">
                <button type="button"
                    class="rounded border border-gray-400 px-4 py-2 hover:bg-gray-50 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-blue-700"
                    @click="closeRevokeDialog">
                    {{ t.revoke.keep }}
                </button>
                <button type="button"
                    class="rounded bg-red-700 px-4 py-2 text-white hover:bg-red-800 focus:outline focus:outline-2 focus:outline-offset-2 focus:outline-red-700 disabled:opacity-60"
                    :disabled="revoking" @click="confirmRevoke">
                    {{ t.revoke.confirm }}
                </button>
            </div>
        </dialog>
    </main>
</template>