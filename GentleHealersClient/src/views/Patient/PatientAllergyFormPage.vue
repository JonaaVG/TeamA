<template>
    <div class="min-h-screen bg-blue-50/70 p-4 sm:p-6">
        <div class="mx-auto max-w-2xl">
            <h1 id="page-title" tabindex="-1" class="mb-5 text-2xl font-bold text-blue-950">
                {{ isEditing ? tf.editTitle : tf.addTitle }}
            </h1>

            <form @submit.prevent="handleSubmit" novalidate
                class="flex flex-col gap-4 rounded-xl border border-slate-300 bg-white p-4 shadow-xs sm:p-5">
                <div>
                    <label for="allergy-substance" class="mb-1 block text-sm text-slate-800">{{ tf.substanceLabel
                    }}</label>
                    <input id="allergy-substance" v-model="form.substance" type="text" maxlength="150"
                        :class="inputClass" />
                </div>

                <div>
                    <label for="allergy-severity" class="mb-1 block text-sm text-slate-800">{{ tf.severityLabel
                    }}</label>
                    <select id="allergy-severity" v-model="form.severity" aria-required="true" :class="inputClass">
                        <option value="" disabled>{{ tf.severityPlaceholder }}</option>
                        <option v-for="value in severityOptions" :key="value" :value="value">
                            {{ t.severity[value] }}
                        </option>
                    </select>
                </div>
                <div v-if="isEditing">
                    <label for="allergy-active" class="mb-1 block text-sm text-slate-800">{{ tf.activeLabel }}</label>
                    <select id="allergy-active" v-model="form.isActive" aria-required="true" :class="inputClass">
                        <option :value="true">{{ t.yes }}</option>
                        <option :value="false">{{ t.no }}</option>
                    </select>
                </div>
                <p v-if="errorMessage" role="alert" class="text-sm font-medium text-red-700">{{ errorMessage }}</p>

                <div class="flex items-center justify-between gap-3">
                    <button type="button" @click="goBack"
                        class="rounded-lg border border-slate-400 bg-white px-4 py-2 text-sm font-bold text-blue-950 transition hover:bg-slate-50">
                        {{ tf.cancel }}
                    </button>
                    <button type="submit" :disabled="isSaving || isLoading"
                        class="rounded-lg bg-blue-950 px-4 py-2 text-sm font-bold text-white transition hover:bg-blue-900 disabled:opacity-50">
                        {{ isSaving ? tf.saving : tf.save }}
                    </button>
                </div>
            </form>
        </div>
    </div>
</template>

<script setup>
import { ref, reactive, computed, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'
import { useToast } from '@/features/shared/useToast.js'

const props = defineProps({
    patientId: { type: Number, required: true },
    // Only set on the edit route; null means "add"
    allergyId: { type: Number, default: null }
})

const router = useRouter()
const { showToast } = useToast()
const t = nl.allergy
const tf = t.form

const inputClass =
    'w-full rounded-lg border border-slate-400 bg-white px-3 py-2.5 text-sm text-slate-800 focus:border-blue-950 focus:outline-none focus:ring-1 focus:ring-blue-950'

// These values are stored in the database, so they must match the API's allowed values
const severityOptions = ['Mild', 'Matig', 'Ernstig']

const isEditing = computed(() => props.allergyId !== null)
const form = reactive({ substance: '', severity: '', isActive: true })
const errorMessage = ref('')
const isLoading = ref(false)
const isSaving = ref(false)

const goBack = () => router.push({ name: 'patient-record', params: { patientId: props.patientId } })

// When editing, load the current values into the form
onMounted(async () => {
    if (!isEditing.value) return
    isLoading.value = true
    try {
        const { data } = await api.get(`/patient/${props.patientId}/allergies/${props.allergyId}`)
        form.substance = data.substance
        form.severity = data.severity ?? ''
        form.isActive = data.isActive
    } catch (error) {
        errorMessage.value = error.response?.data?.message || t.errors.load
    } finally {
        isLoading.value = false
    }
})

const handleSubmit = async () => {
    errorMessage.value = ''

    if (!form.substance.trim()) {
        errorMessage.value = tf.errors.required
        return
    }
    if (!form.severity) {
        errorMessage.value = tf.errors.severityRequired
        return
    }
    const payload = {
        substance: form.substance.trim(),
        severity: form.severity,
        isActive: form.isActive
    }

    isSaving.value = true
    try {
        const baseUrl = `/patient/${props.patientId}/allergies`
        if (isEditing.value) {
            await api.put(`${baseUrl}/${props.allergyId}`, payload)
        } else {
            await api.post(baseUrl, payload)
        }
        showToast(isEditing.value ? tf.updated : tf.added, 'success')
        goBack()
    } catch (error) {
        errorMessage.value = error.response?.data?.message || tf.errors.generic
    } finally {
        isSaving.value = false
    }
}
</script>