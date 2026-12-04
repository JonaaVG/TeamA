<template>
  <div class="p-6">
    <h1 id="page-title" tabindex="-1" class="text-3xl font-bold text-blue-950">
      {{ t.title }}
    </h1>
    <p class="mt-2 text-blue-950">{{ t.subtitle }}</p>

    <div class="mt-8 overflow-x-auto rounded-2xl border-2 border-sky-500 bg-white">
      <table class="w-full text-left text-blue-950">
        <caption class="sr-only">{{ t.tableCaption }}</caption>
        <thead>
          <tr class="border-b border-blue-950">
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.createdAt }}</th>
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.department }}</th>
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.treatment }}</th>
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.referredBy }}</th>
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.expiresAt }}</th>
            <th scope="col" class="px-4 py-4 font-semibold">{{ t.action }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-if="isLoading">
            <td colspan="6" role="status" class="px-4 py-6 text-center">{{ t.loading }}</td>
          </tr>
          <tr v-else-if="errorMessage">
            <td colspan="6" role="alert" class="px-4 py-6 text-center text-red-700">
              {{ errorMessage }}
            </td>
          </tr>
          <tr v-else-if="!referrals.length">
            <td colspan="6" role="status" class="px-4 py-6 text-center">{{ t.empty }}</td>
          </tr>
          <tr
            v-for="r in referrals"
            :key="r.referralTreatmentId"
            class="border-b border-blue-950/60 last:border-b-0"
          >
            <td class="px-4 py-3">{{ formatDate(r.createdAt) }}</td>
            <td class="px-4 py-3">{{ r.department }}</td>
            <td class="px-4 py-3">{{ r.treatmentDescription }}</td>
            <td class="px-4 py-3">{{ r.generalPractitionerName }}</td>
            <td class="px-4 py-3">{{ formatDate(r.expiresAt) }}</td>
            <td class="px-4 py-3">
              <button
                type="button"
                class="text-sky-700 hover:underline focus-visible:outline focus-visible:outline-2"
                :aria-label="planLabel(r)"
                @click="plan(r.referralTreatmentId)"
              >
                {{ t.plan }} <span aria-hidden="true">›</span>
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<script setup>
import { ref, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import api from '@/services/api'
import nl from '@/features/patients/nl.json'

const t = nl.referrals

const router = useRouter()

const referrals = ref([])
const isLoading = ref(true)
const errorMessage = ref('')

const formatDate = (iso) =>
  new Date(iso).toLocaleDateString('nl-NL', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  })

// Build the spoken label for the whole row, so a screen reader announces
// all row data when the "plan" button receives focus.
const planLabel = (r) =>
  t.planAriaLabel
    .replace('{treatment}', r.treatmentDescription)
    .replace('{department}', r.department)
    .replace('{createdAt}', formatDate(r.createdAt))
    .replace('{referredBy}', r.generalPractitionerName)
    .replace('{expiresAt}', formatDate(r.expiresAt))

const plan = (referralTreatmentId) => {
  router.push({
    name: 'patient-appointment-scheduling',
    params: { referralTreatmentId },
  })
}

onMounted(async () => {
  try {
    const response = await api.get(`/referral/patient/referrals`)
    referrals.value = response.data
  } catch (error) {
    errorMessage.value =
      error.response?.status === 403 ? t.forbidden : t.error
  } finally {
    isLoading.value = false
  }
})
</script>
