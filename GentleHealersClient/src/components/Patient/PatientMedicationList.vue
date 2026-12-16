<template>
    <section aria-labelledby="medication-heading" :aria-busy="isLoading"
        class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
        <h2 id="medication-heading" class="mb-3 text-lg font-bold text-blue-950">{{ t.heading }}</h2>

        <p v-if="errorMessage" role="alert" class="mb-3 text-sm font-medium text-red-700">{{ errorMessage }}</p>

        <p v-if="isLoading" role="status" aria-live="polite" aria-atomic="true" class="text-sm text-slate-500">{{ t.loading }}</p>
        <p v-else-if="!items.length && !errorMessage" role="status" aria-live="polite" class="text-sm text-slate-500">{{ t.empty }}</p>
        <p v-if="!isLoading && !errorMessage && items.length > 0" class="sr-only" role="status" aria-live="polite" aria-atomic="true">
            {{ items.length }} {{ items.length === 1 ? 'medicijn geladen.' : 'medicijnen geladen.' }}
        </p>

        <div v-else-if="items.length" class="max-h-80 overflow-auto" tabindex="0" role="region"
    aria-labelledby="medication-heading">
            <table class="w-full text-left text-sm">
                <caption class="sr-only">{{ t.heading }}</caption>
                <thead>
                    <tr class="border-b border-slate-300 text-slate-600">
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colName }}</th>
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colDosage }}</th>
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colFrequency }}</th>
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colActive }}</th>
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colStoppedAt }}</th>
                        <th scope="col" class="py-2 pr-3 font-medium">{{ t.colPrescribedAt }}</th>
                        <th v-if="canEdit" scope="col" class="py-2">
                            <span class="sr-only">{{ t.colActions }}</span>
                        </th>
                    </tr>
                </thead>
                <tbody>
                    <tr v-for="item in items" :key="item.medicationId" class="border-b border-slate-200">
                        <td class="py-2 pr-3 font-semibold text-blue-950">{{ item.medicationName }}</td>
                        <td class="py-2 pr-3">{{ item.dosage }}</td>
                        <td class="py-2 pr-3">{{ item.frequency }}</td>
                        <td class="py-2 pr-3">
                            <span class="rounded-full px-2 py-0.5 text-xs font-bold"
                                :class="item.isActive ? 'bg-green-100 text-green-800' : 'bg-slate-200 text-slate-700'">
                                {{ item.isActive ? t.yes : t.no }}
                            </span>
                        </td>
                        <td>{{ item.stoppedAt ? new Date(item.stoppedAt).toLocaleDateString('nl-NL', { day: '2-digit', month: '2-digit', year: 'numeric' }) : 'Niet gestopt' }}</td>
                        <td class="py-2 pr-3 whitespace-nowrap">{{ formatDate(item.prescribedAt) }}</td>
                        <!-- Only the general practitioner sees the action buttons -->
                        <td v-if="canEdit" class="py-2 text-right whitespace-nowrap">
                            <div v-if="confirmingId === item.medicationId" role="group"
                                :aria-label="formatText(t.removeLabel, { name: item.medicationName })"
                                class="inline-flex items-center gap-2">
                                <span class="text-sm text-slate-700">{{ t.confirmQuestion }}</span>
                                <button type="button" @click="removeItem(item)"
                                    class="rounded-lg bg-red-700 px-3 py-1.5 text-sm font-bold text-white transition hover:bg-red-800">
                                    {{ t.confirmYes }}
                                </button>
                                <button type="button" @click="confirmingId = null"
                                    class="rounded-lg border border-slate-400 bg-white px-3 py-1.5 text-sm font-bold text-blue-950 transition hover:bg-slate-50">
                                    {{ t.confirmNo }}
                                </button>
                            </div>
                            <div v-else class="inline-flex items-center gap-2">
                                <RouterLink
                                    :to="{ name: 'patient-medication-edit', params: { patientId, medicationId: item.medicationId } }"
                                    :aria-label="formatText(t.editLabel, { name: item.medicationName })"
                                    class="inline-flex items-center gap-1.5 rounded-lg border border-slate-400 bg-white px-3 py-1.5 text-sm font-bold text-blue-950 transition hover:bg-slate-50">
                                    <Pencil class="size-4" aria-hidden="true" />
                                    {{ t.editButton }}
                                </RouterLink>
                                <button type="button" @click="confirmingId = item.medicationId" v-if="item.isActive"
                                    :aria-label="formatText(t.removeLabel, { name: item.medicationName })"
                                    class="inline-flex items-center gap-1.5 rounded-lg border border-red-300 bg-white px-3 py-1.5 text-sm font-bold text-red-700 transition hover:bg-red-50">
                                    <Trash2 class="size-4" aria-hidden="true" />
                                    {{ t.removeButton }}
                                </button>
                            </div>
                        </td>
                    </tr>
                </tbody>
            </table>
        </div>

        <!-- Add button below the table (also when the list is empty) -->
        <div v-if="canEdit" class="mt-4">
            <RouterLink :to="{ name: 'patient-medication-add', params: { patientId } }"
                class="inline-flex items-center gap-2 rounded-lg bg-blue-950 px-4 py-2 text-sm font-bold text-white transition hover:bg-blue-900">
                <Plus class="size-4" aria-hidden="true" />
                {{ t.addButton }}
            </RouterLink>
        </div>
    </section>
</template>

<script setup>
import { ref, computed, onMounted, watch } from 'vue'
import { Pencil, Trash2, Plus } from 'lucide-vue-next'
import api from '@/services/api'
import { parseJwt } from '@/services/JwtParser.js'
import nl from '@/features/patients/nl.json'
import { useToast } from '@/features/shared/useToast.js'

const props = defineProps({
    patientId: { type: [Number, String], required: true }
})

const { showToast } = useToast()
const t = nl.medication

const formatText = (template, vars = {}) =>
    Object.entries(vars).reduce(
        (str, [key, value]) => str.replaceAll(`{${key}}`, String(value)),
        template
    )

const formatDate = (value) => new Date(value).toLocaleDateString('nl-NL')

// Only general practitioners may change the record; the API and RLS enforce this as well
const claims = computed(() => {
    const token = localStorage.getItem('token')
    return token ? parseJwt(token) : null
})
const canEdit = computed(() => claims.value?.role === 'GeneralPractitioner')

const items = ref([])
const isLoading = ref(true)
const errorMessage = ref('')
const confirmingId = ref(null) // medicationId of the row that waits for confirmation

const loadItems = async () => {
    errorMessage.value = ''
    isLoading.value = true
    try {
        const { data } = await api.get(`/patient/${props.patientId}/medications`)
        items.value = data
    } catch (error) {
        items.value = []
        errorMessage.value = error.response?.data?.message || t.errors.load
    } finally {
        isLoading.value = false
    }
}

const removeItem = async (item) => {
    errorMessage.value = ''
    try {
        // The API deactivates the medication (IsActive = 0), it does not delete the row
        await api.delete(`/patient/${props.patientId}/medications/${item.medicationId}`)
        confirmingId.value = null
        showToast(t.removed, 'success')
        await loadItems()
    } catch (error) {
        confirmingId.value = null
        errorMessage.value = error.response?.data?.message || t.errors.remove
    }
}

onMounted(loadItems)
watch(() => props.patientId, loadItems)
</script>
