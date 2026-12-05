<template>
  <main class="profile-page">
    <h1 id="page-title" tabindex="-1">{{ t.title }}</h1>

    <p v-if="isLoading" role="status" class="notice">Gegevens laden...</p>

    <form v-if="!isLoading && profile" class="profile-form" @submit.prevent="saveProfile">
      <section class="form-section personal-section" aria-labelledby="personal-heading">
        <h2 id="personal-heading" tabindex="0" aria-describedby="read-only-note">{{ t.personalDetails }}</h2>
        <p id="read-only-note" class="section-note" tabindex="0">{{ t.readOnlyNote }}</p>
        <div class="field-grid">
          <label class="field" for="profile-first-name">
            <span>{{ t.firstName }} *</span>
            <input id="profile-first-name" v-model.trim="profile.firstName" type="text" autocomplete="given-name" maxlength="100" required />
          </label>
          <label class="field" for="profile-last-name">
            <span>{{ t.lastName }} *</span>
            <input id="profile-last-name" v-model.trim="profile.lastName" type="text" autocomplete="family-name" maxlength="100" required />
          </label>
          <label class="field" for="profile-bsn">
            <span>{{ t.bsn }}</span>
            <input id="profile-bsn" type="text" :value="profile.bsn" disabled aria-describedby="read-only-note" />
          </label>
          <label class="field" for="profile-date-of-birth">
            <span>{{ t.dateOfBirth }}</span>
            <input id="profile-date-of-birth" type="text" :value="formatDate(profile.dateOfBirth)" disabled aria-describedby="read-only-note" />
          </label>
        </div>
      </section>

      <section class="form-section" aria-labelledby="contact-heading">
        <h2 id="contact-heading">{{ t.contactDetails }}</h2>
        <div class="field-grid">
          <label class="field" for="profile-phone">
            <span>{{ t.phone }} *</span>
            <input id="profile-phone" :value="profile.phone" type="tel" autocomplete="tel" minlength="8" maxlength="30" aria-describedby="phone-help" required @input="updatePhone" />
            <span id="phone-help" class="field-help">{{ t.phoneHelp }}</span>
          </label>
          <label class="field" for="profile-email">
            <span>{{ t.email }} *</span>
            <input id="profile-email" v-model.trim="profile.email" type="email" autocomplete="email" maxlength="256" required />
          </label>
          <label class="field" for="profile-city">
            <span>{{ t.city }} *</span>
            <input id="profile-city" v-model.trim="profile.city" type="text" autocomplete="address-level2" maxlength="100" required />
          </label>
          <label class="field" for="profile-postal-code">
            <span>{{ t.postalCode }} *</span>
            <input id="profile-postal-code" v-model.trim="profile.postalCode" type="text" autocomplete="postal-code" maxlength="7" pattern="[1-9][0-9]{3} ?[A-Za-z]{2}" required />
          </label>
          <label class="field" for="profile-street">
            <span>{{ t.street }} *</span>
            <input id="profile-street" v-model.trim="profile.street" type="text" autocomplete="address-line1" maxlength="150" required />
          </label>
          <label class="field" for="profile-house-number">
            <span>{{ t.houseNumber }} *</span>
            <input id="profile-house-number" v-model.number="profile.houseNumber" type="number" min="1" step="1" autocomplete="address-line2" required />
          </label>
          <label class="field" for="profile-house-number-addition">
            <span>{{ t.houseNumberAddition }}</span>
            <input id="profile-house-number-addition" v-model.trim="profile.houseNumberAddition" type="text" maxlength="10" />
          </label>
        </div>
      </section>

      <section class="form-section insurance-section" aria-labelledby="insurance-heading">
        <h2 id="insurance-heading">{{ t.insuranceDetails }}</h2>
        <div class="field-grid">
          <label class="field" for="profile-health-insurer">
            <span>{{ t.healthInsurer }} *</span>
            <select id="profile-health-insurer" v-model="profile.healthInsurerId" required>
              <option value="" disabled>{{ t.healthInsurerPlaceholder }}</option>
              <option v-for="insurer in healthInsurers" :key="insurer.healthInsurerId" :value="insurer.healthInsurerId">
                {{ insurer.name }}
              </option>
            </select>
          </label>
          <label class="field" for="profile-policy-number">
            <span>{{ t.policyNumber }} *</span>
            <input id="profile-policy-number" v-model.trim="profile.policyNumber" type="text" maxlength="50" required />
          </label>
        </div>
      </section>

      <div class="form-footer">
        <p class="required-note">{{ t.requiredFields }}</p>
        <div class="form-actions">
          <button class="button button-secondary" type="button" :disabled="isSaving" @click="cancelChanges">
            {{ t.cancel }}
          </button>
          <button class="button button-primary" type="submit" :disabled="isSaving">
            {{ isSaving ? t.saving : t.save }}
          </button>
        </div>
        <p ref="errorNotice" v-show="errorMessage && profile" tabindex="-1" role="alert" aria-live="assertive" aria-atomic="true" class="notice error-message">{{ errorMessage }}</p>
        <p ref="successNotice" v-show="successMessage" tabindex="-1" aria-live="polite" aria-atomic="true" class="notice success-message">{{ successMessage }}</p>
      </div>
    </form>

    <p ref="loadErrorNotice" v-show="errorMessage && !profile" tabindex="-1" role="alert" aria-live="assertive" aria-atomic="true" class="notice error-message">{{ errorMessage }}</p>
  </main>
</template>

<script setup>
import { nextTick, onMounted, ref } from 'vue'
import t from '@/features/patientProfile/nl.json'
import { getPatientProfile, getPatientProfileHealthInsurers, updatePatientProfile } from '@/services/patientProfile'

const profile = ref(null)
const savedProfile = ref(null)
const healthInsurers = ref([])
const isLoading = ref(true)
const isSaving = ref(false)
const errorMessage = ref('')
const successMessage = ref('')
const errorNotice = ref(null)
const successNotice = ref(null)
const loadErrorNotice = ref(null)

async function focusFeedbackNotice(notice) {
  await nextTick()
  notice.value?.focus()
}

function copyProfile(value) {
  return {
    firstName: value.firstName,
    lastName: value.lastName,
    email: value.email,
    street: value.street,
    houseNumber: value.houseNumber ?? '',
    houseNumberAddition: value.houseNumberAddition ?? '',
    postalCode: value.postalCode,
    city: value.city,
    phone: value.phone,
    bsn: value.bsn,
    dateOfBirth: value.dateOfBirth,
    healthInsurerId: value.healthInsurerId ?? '',
    policyNumber: value.policyNumber,
  }
}

function formatDate(value) {
  if (!value) return ''
  const [year, month, day] = value.slice(0, 10).split('-')
  return `${day}-${month}-${year}`
}

function updatePhone(event) {
  let digitCount = 0
  let filtered = ''

  for (const character of event.target.value) {
    if (/[0-9]/.test(character)) {
      if (digitCount < 15) {
        filtered += character
        digitCount += 1
      }
    } else if (character === '+' && filtered.length === 0) {
      filtered += character
    } else if (/[\s().-]/.test(character)) {
      filtered += character
    }
  }

  event.target.value = filtered
  profile.value.phone = filtered.trim()
}

async function loadProfile() {
  isLoading.value = true
  errorMessage.value = ''
  try {
    const [patientProfile, insurers] = await Promise.all([getPatientProfile(), getPatientProfileHealthInsurers()])
    healthInsurers.value = insurers
    profile.value = copyProfile(patientProfile)
    savedProfile.value = copyProfile(patientProfile)
  } catch {
    errorMessage.value = t.loadError
  } finally {
    isLoading.value = false
  }
}

async function saveProfile() {
  if (!profile.value || isSaving.value) return

  const phoneDigitCount = profile.value.phone.replace(/\D/g, '').length
  if (phoneDigitCount < 8 || phoneDigitCount > 15) {
    errorMessage.value = t.invalidPhone
    successMessage.value = ''
    await focusFeedbackNotice(errorNotice)
    return
  }

  isSaving.value = true
  errorMessage.value = ''
  successMessage.value = ''
  try {
    const updated = await updatePatientProfile({
      firstName: profile.value.firstName,
      lastName: profile.value.lastName,
      email: profile.value.email,
      street: profile.value.street,
      houseNumber: profile.value.houseNumber === '' ? null : Number(profile.value.houseNumber),
      houseNumberAddition: profile.value.houseNumberAddition || null,
      postalCode: profile.value.postalCode,
      city: profile.value.city,
      phone: profile.value.phone,
      healthInsurerId: profile.value.healthInsurerId,
      policyNumber: profile.value.policyNumber,
    })
    profile.value = copyProfile(updated)
    savedProfile.value = copyProfile(updated)
    successMessage.value = t.success
    await focusFeedbackNotice(successNotice)
  } catch (error) {
    const fieldErrors = error.response?.data?.errors
    const phoneHasError = fieldErrors && Object.keys(fieldErrors)
      .some((field) => field.toLowerCase() === 'phone')

    if (error.response?.status === 409) errorMessage.value = t.emailConflict
    else if (phoneHasError) errorMessage.value = t.invalidPhone
    else errorMessage.value = error.response?.data?.message || t.saveError
    await focusFeedbackNotice(errorNotice)
  } finally {
    isSaving.value = false
  }
}

function cancelChanges() {
  if (!savedProfile.value) return
  profile.value = copyProfile(savedProfile.value)
  errorMessage.value = ''
  successMessage.value = ''
}

onMounted(async () => {
  await loadProfile()
  if (errorMessage.value && !profile.value) {
    await focusFeedbackNotice(loadErrorNotice)
  }
})
</script>

<style scoped>
.profile-page {
  min-height: calc(100svh - 60px);
  padding: 18px 16px 32px;
  background: #eaf3fc;
  color: #153b70;
  font-family: Arial, sans-serif;
  line-height: 1.4;
}

h1, .profile-form { width: min(1120px, 100%); margin-right: auto; margin-left: auto; }
h1 { margin-top: 0; margin-bottom: 12px; font-size: 1.5rem; font-weight: 700; }
h1:focus-visible, input:focus-visible, select:focus-visible, button:focus-visible {
  outline: 3px solid #0876d1;
  outline-offset: 3px;
}
.personal-section h2:focus-visible, .section-note:focus-visible { outline: 3px solid #0876d1; outline-offset: 3px; }
.profile-form { overflow: hidden; border: 1px solid #aebed2; border-radius: 9px; background: #fff; }
.form-section { padding: 16px 18px; }
.form-section + .form-section { border-top: 1px solid #d5deea; }
h2 { margin: 0 0 12px; font-size: 1.2rem; font-weight: 700; }
.section-note { margin: -4px 0 12px; color: #344967; font-size: .9rem; }
.field-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px 24px; }
.field { display: grid; gap: 5px; min-width: 0; color: #153b70; font-size: .9rem; font-weight: 700; }
.field-help { color: #344967; font-size: .8rem; font-weight: 400; }
.field input, .field select {
  width: 100%; min-height: 42px; border: 1px solid #aebed2; border-radius: 8px; padding: 8px 11px;
  background: #fff; color: #172b45; font: inherit; font-weight: 400;
}
.field input[disabled] { background: #f0f5fb; color: #344967; opacity: 1; cursor: not-allowed; }
.form-footer { padding: 0 18px 18px; }
.required-note { margin: 0 0 10px; font-size: .875rem; }
.form-actions { display: flex; justify-content: space-between; gap: 12px; }
.button { min-width: 124px; min-height: 42px; border: 1px solid #153b70; border-radius: 8px; padding: 8px 16px; font: inherit; font-weight: 700; cursor: pointer; }
.button:disabled { cursor: not-allowed; opacity: .6; }
.button-primary { background: #153b70; color: #fff; }
.button-secondary { background: #fff; color: #153b70; }
.notice { width: min(1120px, 100%); margin: 0 auto 12px; padding: 12px 14px; border-radius: 8px; background: #fff; }
.form-footer .notice { width: 100%; margin: 12px 0 0; }
.error-message { border: 1px solid #8b1e1e; color: #741b1b; }
.success-message { border: 1px solid #256b43; color: #155d36; }
@media (max-width: 640px) {
  .profile-page { padding: 14px 10px 24px; }
  .form-section { padding: 14px 12px; }
  .field-grid { grid-template-columns: minmax(0, 1fr); gap: 10px; }
  .form-footer { padding: 0 12px 14px; }
  .form-actions { flex-direction: column-reverse; }
  .button { width: 100%; }
}
</style>
