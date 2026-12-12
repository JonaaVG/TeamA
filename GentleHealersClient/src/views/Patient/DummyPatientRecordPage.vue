<template>
    <div class="min-h-screen bg-blue-50/70 p-4 sm:p-6">
        <div class="mx-auto max-w-7xl">
            <h1 id="page-title" tabindex="-1" class="mb-5 text-2xl font-bold text-blue-950">
                {{ t.title }}
            </h1>

            <!-- Simple test page: both components below each other -->
            <div class="flex flex-col gap-4">
                <PatientMedicationList :patient-id="patientId" />
                <PatientAllergyList :patient-id="patientId" />
            </div>
        </div>
    </div>
</template>

<script setup>
import PatientMedicationList from '@/components/patient/PatientMedicationList.vue'
import PatientAllergyList from '@/components/patient/PatientAllergyList.vue'
import nl from '@/features/patients/nl.json'

defineProps({
    patientId: { type: Number, required: true }
})

const t = nl.record
</script>
