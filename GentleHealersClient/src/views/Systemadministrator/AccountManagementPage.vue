<template>
  <main class="account-page">
    <div class="account-content">
      <h1 id="page-title" ref="pageTitle" tabindex="-1" aria-describedby="page-introduction">{{ text.title }}</h1>
      <p id="page-introduction" class="introduction" tabindex="0">{{ text.introduction }}</p>

      <section class="account-card" aria-labelledby="page-title" :aria-busy="isLoading || isSubmitting">

        <p v-if="loadError" ref="feedback" class="feedback error" role="alert" tabindex="-1" aria-live="assertive">
          {{ loadError }}
        </p>
        <p v-else-if="errorMessage" ref="feedback" class="feedback error" role="alert" tabindex="-1" aria-live="assertive">
          {{ errorMessage }}
        </p>
        <StatusMessage variant="success" :empty="!successMessage">
          {{ successMessage }}
        </StatusMessage>

        <form class="account-form" @submit.prevent="createAccount">
          <div class="field-grid">
            <label class="field" for="account-first-name">
              <span>{{ text.firstName }} *</span>
              <input
                id="account-first-name"
                v-model.trim="form.firstName"
                type="text"
                autocomplete="given-name"
                maxlength="100"
                required
                :disabled="isLoading || isSubmitting || Boolean(loadError)"
              />
            </label>

            <label class="field" for="account-last-name">
              <span>{{ text.lastName }} *</span>
              <input
                id="account-last-name"
                v-model.trim="form.lastName"
                type="text"
                autocomplete="family-name"
                maxlength="100"
                required
                :disabled="isLoading || isSubmitting || Boolean(loadError)"
              />
            </label>

            <label class="field" for="account-email">
              <span>{{ text.email }} *</span>
              <input
                id="account-email"
                v-model.trim="form.email"
                type="email"
                autocomplete="email"
                maxlength="255"
                required
                :disabled="isLoading || isSubmitting || Boolean(loadError)"
                @keydown.enter="focusRoleWhenUnselected"
              />
            </label>

            <div class="field">
              <label for="account-role">{{ text.role }} *</label>
              <AccessibleSelect
                id="account-role"
                ref="roleSelect"
                :model-value="form.roleName"
                :options="roleOptions"
                :placeholder="text.chooseRole"
                described-by="role-help"
                required
                :disabled="isLoading || isSubmitting || Boolean(loadError)"
                @update:model-value="selectRole"
                @tab-commit="focusNextRoleField"
              />
            </div>

            <div v-if="form.roleName === 'Specialist'" class="field">
              <label for="account-specialty">{{ text.specialty }} *</label>
              <AccessibleSelect
                id="account-specialty"
                ref="specialtySelect"
                :model-value="form.specialtyId"
                :options="specialtyOptions"
                :placeholder="text.chooseSpecialty"
                described-by="specialty-help"
                required
                :disabled="isLoading || isSubmitting || specialties.length === 0 || Boolean(loadError)"
                @update:model-value="selectSpecialty"
                @tab-commit="focusSubmitButton"
              />
              <span v-if="specialties.length === 0 && !isLoading" class="field-help">
                {{ text.specialtyUnavailable }}
              </span>
            </div>

            <div v-if="form.roleName === 'GeneralPractitioner'" class="field">
              <label for="account-practice">{{ text.practice }} *</label>
              <AccessibleSelect
                id="account-practice"
                ref="practiceSelect"
                :model-value="form.practiceId"
                :options="practiceOptions"
                :placeholder="text.choosePractice"
                described-by="practice-help"
                required
                :disabled="isLoading || isSubmitting || practices.length === 0 || Boolean(loadError)"
                @update:model-value="selectPractice"
                @tab-commit="focusSubmitButton"
              />
              <span v-if="practices.length === 0 && !isLoading" class="field-help">
                {{ text.practiceUnavailable }}
              </span>
            </div>

            <div v-if="form.roleName === 'HealthInsurer'" class="field">
              <label for="account-insurer">{{ text.healthInsurer }} *</label>
              <AccessibleSelect
                id="account-insurer"
                ref="insurerSelect"
                v-model="form.healthInsurerId"
                :options="insurerOptions"
                :placeholder="text.chooseHealthInsurer"
                :described-by="insurers.length === 0 && !isLoading ? 'insurer-help' : ''"
                required
                :disabled="isLoading || isSubmitting || insurers.length === 0 || Boolean(loadError)"
                @update:model-value="clearMessages"
                @tab-commit="focusSubmitButton"
              />
              <span v-if="insurers.length === 0 && !isLoading" id="insurer-help" class="field-help">
                {{ text.healthInsurerUnavailable }}
              </span>
            </div>
          </div>

          <div class="form-footer">
            <p class="required-note">{{ text.requiredFields }}</p>
            <button
              ref="submitButton"
              class="primary-button"
              type="submit"
              :disabled="isLoading || isSubmitting || Boolean(loadError) || !roles.length"
            >
              {{ isSubmitting ? text.creating : text.create }}
            </button>
          </div>
        </form>
      </section>
    </div>
  </main>
</template>

<script setup>
import { computed, onMounted, nextTick, reactive, ref } from 'vue'
import api from '@/services/api'
import text from '@/features/accountManagement/nl.json'
import StatusMessage from '@/components/StatusMessage.vue'
import AccessibleSelect from '@/components/AccessibleSelect.vue'

const roles = ref([])
const specialties = ref([])
const practices = ref([])
const insurers = ref([])
const isLoading = ref(true)
const isSubmitting = ref(false)
const loadError = ref('')
const errorMessage = ref('')
const successMessage = ref('')
const feedback = ref(null)
const pageTitle = ref(null)
const roleSelect = ref(null)
const specialtySelect = ref(null)
const practiceSelect = ref(null)
const insurerSelect = ref(null)
const submitButton = ref(null)

const emptyForm = () => ({
  firstName: '',
  lastName: '',
  email: '',
  roleName: '',
  specialtyId: null,
  practiceId: null,
  healthInsurerId: null,
})

const form = reactive(emptyForm())
const roleOptions = computed(() => roles.value.map((role) => ({
  value: role.name,
  label: roleLabel(role.name),
})))
const specialtyOptions = computed(() => specialties.value.map((specialty) => ({
  value: specialty.specialtyId,
  label: specialty.name,
})))
const practiceOptions = computed(() => practices.value.map((practice) => ({
  value: practice.practiceId,
  label: practice.practiceName,
})))
const insurerOptions = computed(() => insurers.value.map((insurer) => ({
  value: insurer.healthInsurerId,
  label: insurer.name,
})))

function roleLabel(roleName) {
  const labels = {
    SystemAdministrator: 'Systeembeheerder',
    GeneralPractitioner: 'Huisarts',
    Specialist: 'Specialist',
    Nurse: 'Verpleegkundige',
    AdministrativeStaff: 'Administratief medewerker',
    HealthInsurer: text.healthInsurer,
  }

  return labels[roleName] ?? roleName
}

function clearMessages() {
  errorMessage.value = ''
  successMessage.value = ''
  if (form.roleName !== 'Specialist') form.specialtyId = null
  if (form.roleName !== 'GeneralPractitioner') form.practiceId = null
  if (form.roleName !== 'HealthInsurer') form.healthInsurerId = null
}

function selectRole(roleName) {
  form.roleName = roleName
  clearMessages()
}

function selectSpecialty(specialtyId) {
  form.specialtyId = Number(specialtyId)
  clearMessages()
}

function selectPractice(practiceId) {
  form.practiceId = Number(practiceId)
  clearMessages()
}

async function focusSubmitButton() {
  await nextTick()
  submitButton.value?.focus()
}

async function focusNextRoleField(roleName) {
  await nextTick()
  if (roleName === 'Specialist' && specialties.value.length > 0) specialtySelect.value?.focus()
  else if (roleName === 'GeneralPractitioner' && practices.value.length > 0) practiceSelect.value?.focus()
  else if (roleName === 'HealthInsurer' && insurers.value.length > 0) insurerSelect.value?.focus()
  else submitButton.value?.focus()
}

function focusRoleWhenUnselected(event) {
  if (form.roleName) return
  event.preventDefault()
  roleSelect.value?.focus()
}

async function focusFeedback() {
  await nextTick()
  feedback.value?.focus()
}

onMounted(async () => {
  if (!document.activeElement || document.activeElement === document.body) {
    pageTitle.value?.focus()
  }
  try {
    const [rolesResponse, specialtiesResponse, practicesResponse, insurersResponse] = await Promise.all([
      api.get('/admin/accounts/roles'),
      api.get('/admin/accounts/specialties'),
      api.get('/admin/accounts/practices'),
      api.get('/admin/accounts/health-insurers'),
    ])

    roles.value = rolesResponse.data
    specialties.value = specialtiesResponse.data
    practices.value = practicesResponse.data
    insurers.value = insurersResponse.data
  } catch (error) {
    loadError.value = error.response?.status === 403
      ? text.adminRequired
      : text.loadError
    await focusFeedback()
    console.error(error)
  } finally {
    isLoading.value = false
  }
})

async function createAccount() {
  clearMessages()

  if (!form.roleName) {
    errorMessage.value = text.roleRequired
    await nextTick()
    roleSelect.value?.focus()
    return
  }

  if (form.roleName === 'Specialist' && !form.specialtyId) {
    errorMessage.value = text.specialtyRequired
    await focusFeedback()
    return
  }

  if (form.roleName === 'GeneralPractitioner' && !form.practiceId) {
    errorMessage.value = text.practiceRequired
    await focusFeedback()
    return
  }

  if (form.roleName === 'HealthInsurer' && !form.healthInsurerId) {
    errorMessage.value = text.healthInsurerRequired
    await focusFeedback()
    return
  }

  isSubmitting.value = true
  try {
    const request = {
      firstName: form.firstName,
      lastName: form.lastName,
      email: form.email,
      roleName: form.roleName,
    }

    if (form.roleName === 'Specialist') request.specialtyId = form.specialtyId
    if (form.roleName === 'GeneralPractitioner') request.practiceId = form.practiceId
    if (form.roleName === 'HealthInsurer') request.healthInsurerId = form.healthInsurerId

    const response = await api.post('/admin/accounts', request)
    const created = response.data
    const fullName = [created.firstName, created.lastName].filter(Boolean).join(' ')
    const email = created.email || form.email

    Object.assign(form, emptyForm())
    successMessage.value = text.success
      .replace('{name}', fullName || `${request.firstName} ${request.lastName}`)
      .replace('{email}', email)
  } catch (error) {
    if (error.response?.status === 409) {
      errorMessage.value = text.emailConflict
    } else if (error.response?.status === 403) {
      errorMessage.value = text.adminRequired
    } else if (error.response?.status === 400 && error.response?.data?.message) {
      errorMessage.value = error.response.data.message
    } else {
      errorMessage.value = text.createError
    }
    console.error(error)
  } finally {
    isSubmitting.value = false
    await focusFeedback()
  }
}
</script>

<style scoped>
.account-page {
  min-height: calc(100svh - 60px);
  padding: 24px 16px 48px;
  background: #eaf4fd;
  color: #12366a;
  font-family: Arial, sans-serif;
  line-height: 1.5;
}

.account-content { width: min(920px, 100%); margin: 0 auto; }
h1 { margin: 0 0 8px; font-size: 1.75rem; }
h2 { margin: 0 0 18px; font-size: 1.25rem; }
.introduction { max-width: 760px; margin: 0 0 20px; }
.account-card { border: 1px solid #9aacc3; border-radius: 10px; padding: 22px; background: #fff; }
.field-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 18px 24px; }
.field { display: grid; gap: 6px; min-width: 0; color: #12366a; font-size: .95rem; font-weight: 700; }
.field input, .field select {
  width: 100%; min-height: 44px; border: 1px solid #9aacc3; border-radius: 8px; padding: 9px 12px;
  background: #fff; color: #172b45; font: inherit; font-weight: 400;
}
.field-help { color: #344967; font-size: .875rem; font-weight: 400; }
.form-footer { display: flex; align-items: center; justify-content: space-between; gap: 16px; margin-top: 24px; }
.required-note { margin: 0; color: #344967; font-size: .875rem; }
.primary-button {
  min-width: 180px; min-height: 44px; border: 2px solid #12366a; border-radius: 8px; padding: 9px 16px;
  background: #12366a; color: #fff; font: inherit; font-weight: 700; cursor: pointer;
}
.primary-button:disabled { cursor: not-allowed; opacity: .6; }
.feedback { margin: 0 0 18px; border-radius: 8px; padding: 13px 15px; background: #fff; }
.feedback:focus-visible, input:focus-visible, select:focus-visible, button:focus-visible, h1:focus-visible {
  outline: 3px solid #0876d1; outline-offset: 3px;
}
.error { border: 1px solid #8b1e1e; color: #741b1b; }
.success { border: 1px solid #256b43; color: #155d36; }

@media (max-width: 640px) {
  .account-page { padding: 16px 10px 28px; }
  .account-card { padding: 16px 12px; }
  .field-grid { grid-template-columns: minmax(0, 1fr); gap: 14px; }
  .form-footer { align-items: stretch; flex-direction: column; }
  .primary-button { width: 100%; }
}
</style>
