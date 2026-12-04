import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import api from '@/services/api'
import AppointmentSchedulePage from '@/views/Patient/AppointmentSchedulePage.vue'

const { route, push, back, showToast } = vi.hoisted(() => ({
  route: { params: { referralTreatmentId: '6301' }, query: {} },
  push: vi.fn(),
  back: vi.fn(),
  showToast: vi.fn(),
}))

vi.mock('vue-router', () => ({
  useRoute: () => route,
  useRouter: () => ({ push, back }),
}))

vi.mock('@/services/api', () => ({
  default: { get: vi.fn(), post: vi.fn() },
}))

vi.mock('@/features/shared/useToast.js', () => ({
  useToast: () => ({ toasts: [], showToast, dismiss: vi.fn() }),
}))

const specialist = { specialistId: 531, fullName: 'Noor Specialist' }
const slotStart = '2027-01-12T10:00:00'
const context = {
  referralTreatmentId: 6301,
  specialtyName: 'Dermatologie',
  treatmentDescription: 'Dermatologisch consult',
  referredBy: 'Huisartsenpraktijk De Linde',
  referredAt: '2026-12-01T00:00:00',
  durationQuarters: 2,
}

describe('Afspraak definitief boeken – Epic 2.3', () => {
  let page

  beforeEach(() => {
    vi.clearAllMocks()
    route.params = { referralTreatmentId: '6301' }
    route.query = {}
    api.get.mockImplementation(async url => {
      if (url === '/referral-treatments/6301/scheduling') return { data: context }
      if (url === '/referral-treatments/6301/specialists') return { data: [specialist] }
      if (url === '/referral-treatments/6301/availability') {
        return {
          data: {
            calendarUnavailable: false,
            days: [{
              date: '2027-01-12',
              slots: [{ start: slotStart, end: '2027-01-12T10:30:00' }],
            }],
          },
        }
      }
      throw new Error(`Unexpected GET ${url}`)
    })
  })

  afterEach(() => {
    page?.unmount()
    page = undefined
  })

  async function openPage() {
    page?.unmount()
    page = mount(AppointmentSchedulePage)
    await flushPromises()
    return page
  }

  async function selectSlotAndOpenPrivacyDialog() {
    await page.get('[role="option"]').trigger('click')
    const planButton = page.findAll('main button').find(button => button.text().trim() === 'Inplannen')
    expect(planButton).toBeDefined()
    await planButton.trigger('click')
    await flushPromises()
  }

  async function confirmPrivacyDialog() {
    const confirmButton = page
      .findAll('[role="dialog"] button')
      .find(button => button.text().trim() === 'Akkoord en afspraak inplannen')
    expect(confirmButton).toBeDefined()
    await confirmButton.trigger('click')
    await flushPromises()
  }

  it('TC 2.3.3 – toont de waarschuwing en verstuurt nog geen boeking vóór akkoord', async () => {
    await openPage()
    await selectSlotAndOpenPrivacyDialog()

    const dialog = page.get('[role="dialog"]')
    expect(dialog.text()).toContain('Noor Specialist')
    expect(dialog.text()).toContain('toestemming')
    expect(dialog.text()).toContain('medische gegevens')
    expect(dialog.text()).toContain('Zonder deze bevestiging wordt de afspraak niet vastgelegd.')
    expect(api.post).not.toHaveBeenCalled()
  })

  it('TC 2.3.3 – slaat geen boeking op wanneer de patiënt de privacy-popup annuleert', async () => {
    await openPage()
    await selectSlotAndOpenPrivacyDialog()

    const cancelButton = page
      .findAll('[role="dialog"] button')
      .find(button => button.text().trim() === 'Annuleren')
    await cancelButton.trigger('click')
    await flushPromises()

    expect(page.find('[role="dialog"]').exists()).toBe(false)
    expect(api.post).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled()
  })

  it('TC 2.3.1 – bevestigt de gekozen specialist en tijd en toont succesfeedback', async () => {
    api.post.mockResolvedValue({ data: { emailSent: true } })
    await openPage()
    await selectSlotAndOpenPrivacyDialog()
    await confirmPrivacyDialog()

    expect(api.post).toHaveBeenCalledWith('/referral-treatments/6301/appointments', {
      specialistId: specialist.specialistId,
      startTime: slotStart,
      acceptsRecordAccess: true,
    })
    expect(showToast).toHaveBeenCalledWith(
      'De afspraak is ingepland en de e-mail is verzonden.',
      'success',
    )
    expect(push).toHaveBeenCalledWith({ name: 'referral-overview' })
  })

  it('TC 2.3.4 – toont een melding als de afspraak wel is geboekt maar de mail faalde', async () => {
    api.post.mockResolvedValue({ data: { emailSent: false } })
    await openPage()
    await selectSlotAndOpenPrivacyDialog()
    await confirmPrivacyDialog()

    expect(showToast).toHaveBeenCalledWith(
      'De afspraak is ingepland, maar de e-mail kon niet worden verzonden.',
      'warning',
    )
    expect(push).toHaveBeenCalledWith({ name: 'referral-overview' })
  })

  it('TC 2.3.1 – toont de API-fout als het tijdslot intussen bezet is geraakt', async () => {
    api.post.mockRejectedValue({
      response: {
        status: 409,
        data: { message: 'Het gekozen tijdslot is niet meer beschikbaar. Kies een ander tijdslot.' },
      },
    })
    await openPage()
    await selectSlotAndOpenPrivacyDialog()
    await confirmPrivacyDialog()

    expect(page.get('[role="alert"]').text()).toContain('niet meer beschikbaar')
    expect(page.find('[role="dialog"]').exists()).toBe(false)
    expect(showToast).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled()
  })

  it('TC 2.3.2 – toont de API-melding wanneer online boeken binnen 24 uur niet is toegestaan', async () => {
    api.post.mockRejectedValue({
      response: {
        status: 400,
        data: { message: 'Online boeken kan niet binnen 24 uur voor de afspraak.' },
      },
    })
    await openPage()
    await selectSlotAndOpenPrivacyDialog()
    await confirmPrivacyDialog()

    expect(page.get('[role="alert"]').text()).toContain('niet binnen 24 uur')
    expect(api.post).toHaveBeenCalledOnce()
    expect(push).not.toHaveBeenCalled()
  })
})
