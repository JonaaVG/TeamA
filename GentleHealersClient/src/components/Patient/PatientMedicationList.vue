<template>
    <section aria-labelledby="medication-heading" class="rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
        <h2 id="medication-heading" class="mb-3 text-lg font-bold text-blue-950">{{ t.heading }}</h2>

        <p v-if="errorMessage" role="alert" class="mb-3 text-sm font-medium text-red-700">{{ errorMessage }}</p>

        <!-- The live region stays in the DOM so screen readers announce changes -->
        <div role="status" class="text-sm text-slate-500">
            <p v-if="isLoading && !items.length">{{ t.loading }}</p>
            <p v-else-if="!items.length && !errorMessage">{{ t.empty }}</p>
        </div>

        <template v-if="items.length">
            <!-- Skip link: only visible on keyboard focus, jumps past all rows -->
            <a href="#medication-end" @click.prevent="skipList"
                class="sr-only focus:not-sr-only focus:mb-2 focus:inline-block focus:rounded focus:text-sm focus:font-bold focus:text-blue-950 focus:underline">
                {{ t.skipList }}
            </a>

            <p class="sr-only">{{ summary }}</p>

            <div class="hidden max-h-80 overflow-auto sm:block">
                <!-- No table semantics: avoids "row 1 of 6" and repeated row headers -->
                <table role="presentation" class="w-full text-left text-sm">
                    <!-- Headers are already part of each row text -->
                    <thead aria-hidden="true">
                        <tr class="border-b border-slate-300 text-slate-600">
                            <th class="py-2 pr-3 font-medium">{{ t.colName }}</th>
                            <th class="py-2 pr-3 font-medium">{{ t.colDosage }}</th>
                            <th class="py-2 pr-3 font-medium">{{ t.colFrequency }}</th>
                            <th class="py-2 pr-3 font-medium">{{ t.colActive }}</th>
                            <th class="py-2 pr-3 font-medium">{{ t.colStoppedAt }}</th>
                            <th class="py-2 pr-3 font-medium">{{ t.colPrescribedAt }}</th>
                            <th v-if="canEdit" class="py-2"></th>
                        </tr>
                    </thead>
                    <!-- Read-only roles get a listbox with one option per row -->
                    <tbody :role="canEdit ? undefined : 'listbox'" :aria-label="canEdit ? undefined : t.tableLabel">
                        <tr v-for="item in items" :key="item.medicationId"
                            :role="canEdit ? undefined : 'option'"
                            :aria-label="canEdit ? undefined : rowText(item)"
                            :aria-selected="canEdit ? undefined : item.medicationId === tabbableId"
                            :tabindex="canEdit ? undefined : (item.medicationId === tabbableId ? 0 : -1)"
                            @focus="activeId = item.medicationId" @keydown="!canEdit && onRowKeydown($event)"
                            class="border-b border-slate-200 focus:outline-2 focus:-outline-offset-2 focus:outline-blue-950">
                            <td class="py-2 pr-3 font-semibold text-blue-950">{{ item.medicationName }}</td>
                            <td class="py-2 pr-3">{{ item.dosage }}</td>
                            <td class="py-2 pr-3">{{ item.frequency }}</td>
                            <td class="py-2 pr-3">
                                <span class="rounded-full px-2 py-0.5 text-xs font-bold"
                                    :class="item.isActive ? 'bg-green-100 text-green-800' : 'bg-slate-200 text-slate-700'">
                                    {{ item.isActive ? t.yes : t.no }}
                                </span>
                            </td>
                            <td class="py-2 pr-3 whitespace-nowrap">
                                <template v-if="item.stoppedAt">{{ formatDate(item.stoppedAt) }}</template>
                                <template v-else>
                                    <span aria-hidden="true">-</span>
                                    <span class="sr-only">{{ t.notStopped }}</span>
                                </template>
                            </td>
                            <td class="py-2 pr-3 whitespace-nowrap">{{ formatDate(item.prescribedAt) }}</td>
                            <!-- Only the general practitioner sees the edit button -->
                            <td v-if="canEdit" class="py-2 text-right whitespace-nowrap">
                                <!-- Accessible name = visible text + the full row -->
                                <RouterLink :id="`medication-edit-${item.medicationId}`"
                                    :to="{ name: 'patient-medication-edit', params: { patientId, medicationId: item.medicationId } }"
                                    :aria-label="`${t.editButton}. ${rowText(item)}`"
                                    class="inline-flex items-center gap-1.5 rounded-lg border border-slate-400 bg-white px-3 py-1.5 text-sm font-bold text-blue-950 transition hover:bg-slate-50">
                                    <Pencil class="size-4" aria-hidden="true" />
                                    {{ t.editButton }}
                                </RouterLink>
                            </td>
                        </tr>
                    </tbody>
                </table>
            </div>

            <ul class="space-y-3 sm:hidden" :aria-label="t.tableLabel">
                <li v-for="item in items" :key="`mobile-${item.medicationId}`" class="rounded-lg border border-slate-200 p-3">
                    <h3 class="font-bold text-blue-950">{{ item.medicationName }}</h3>
                    <dl class="mt-2 grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
                        <div><dt class="font-semibold text-slate-700">{{ t.colDosage }}</dt><dd class="break-words">{{ item.dosage }}</dd></div>
                        <div><dt class="font-semibold text-slate-700">{{ t.colFrequency }}</dt><dd class="break-words">{{ item.frequency }}</dd></div>
                        <div><dt class="font-semibold text-slate-700">{{ t.colActive }}</dt><dd>{{ item.isActive ? t.yes : t.no }}</dd></div>
                        <div><dt class="font-semibold text-slate-700">{{ t.colStoppedAt }}</dt><dd>{{ item.stoppedAt ? formatDate(item.stoppedAt) : t.notStopped }}</dd></div>
                        <div><dt class="font-semibold text-slate-700">{{ t.colPrescribedAt }}</dt><dd>{{ formatDate(item.prescribedAt) }}</dd></div>
                    </dl>
                    <RouterLink v-if="canEdit"
                        :to="{ name: 'patient-medication-edit', params: { patientId, medicationId: item.medicationId } }"
                        :aria-label="`${t.editButton}. ${rowText(item)}`"
                        class="mt-3 inline-flex rounded-lg border border-slate-400 bg-white px-3 py-2 text-sm font-bold text-blue-950 hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-950">
                        {{ t.editButton }}
                    </RouterLink>
                </li>
            </ul>

            <!-- Target of the skip link; the next Tab continues after the table -->
            <p id="medication-end" ref="listEnd" tabindex="-1" class="sr-only focus:not-sr-only focus:text-sm">
                {{ t.listEnd }}
            </p>
        </template>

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
import { Pencil, Plus } from 'lucide-vue-next'
import api from '@/services/api'
import { parseJwt } from '@/services/JwtParser.js'
import nl from '@/features/patients/nl.json'
import { useRowNavigation } from '@/features/patients/useRowNavigation.js'

const props = defineProps({
    patientId: { type: [Number, String], required: true }
})

const t = nl.medication

const formatText = (template, vars = {}) =>
    Object.entries(vars).reduce(
        (str, [key, value]) => str.replaceAll(`{${key}}`, String(value)),
        template
    )

const formatDate = (value) =>
    new Date(value).toLocaleDateString('nl-NL', { day: '2-digit', month: '2-digit', year: 'numeric' })

// Only general practitioners may change the record; the API and RLS enforce this as well
const claims = computed(() => {
    const token = localStorage.getItem('token')
    return token ? parseJwt(token) : null
})
const canEdit = computed(() => claims.value?.role === 'GeneralPractitioner')

const items = ref([])
const isLoading = ref(false)
const errorMessage = ref('')
const listEnd = ref(null)

const { activeId, tabbableId, onRowKeydown } = useRowNavigation(items, 'medicationId')

// Full row as "header: value", in the same order as the columns
const rowText = (item) =>
    [
        [t.colName, item.medicationName],
        [t.colDosage, item.dosage],
        [t.colFrequency, item.frequency],
        [t.colActive, item.isActive ? t.yes : t.no],
        [t.colStoppedAt, item.stoppedAt ? formatDate(item.stoppedAt) : t.notStopped],
        [t.colPrescribedAt, formatDate(item.prescribedAt)]
    ]
        .map(([header, value]) => `${header}: ${value}`)
        .join('. ')

// Screen reader summary above the table, for every role
const summary = computed(() =>
    formatText(t.summary, {
        total: items.value.length,
        active: items.value.filter((item) => item.isActive).length
    })
)

const skipList = () => listEnd.value?.focus()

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

onMounted(loadItems)
watch(() => props.patientId, () => {
    items.value = [] // never show data of the previous patient
    loadItems()
})
</script>
