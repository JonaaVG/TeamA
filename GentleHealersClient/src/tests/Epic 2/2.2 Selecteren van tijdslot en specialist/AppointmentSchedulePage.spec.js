import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import api from '@/services/api'
import AppointmentSchedulePage from '@/views/Patient/AppointmentSchedulePage.vue'
import { addDays, mondayOf, toDateParam } from '@/features/patients/utils/scheduleHelpers'

const { route, push, back } = vi.hoisted(() => ({
  route: { params: { referralTreatmentId: '6001' }, query: {} },
  push: vi.fn(),
  back: vi.fn(),
}))

vi.mock('vue-router', () => ({
  useRoute: () => route,
  useRouter: () => ({ push, back }),
}))

vi.mock('@/services/api', () => ({
  default: { get: vi.fn(), post: vi.fn() },
}))

const specialists = [
  { specialistId: 501, fullName: 'Noor Specialist' },
  { specialistId: 502, fullName: 'Samira Specialist' },
]

const context = {
  referralTreatmentId: 6001,
  specialtyName: 'Dermatologie',
  treatmentDescription: 'Dermatologisch consult',
  referredBy: 'Huisartsenpraktijk De Linde',
  referredAt: '2026-12-01T00:00:00',
  durationQuarters: 2,
}

describe('AppointmentSchedulePage – Epic 2.2', () => {
  let page

  beforeEach(() => {
    route.params = { referralTreatmentId: '6001' }
    route.query = {}
    api.get.mockImplementation(async (url, { params } = {}) => {
      if (url === '/referral-treatments/6001/scheduling') return { data: context }
      if (url === '/referral-treatments/6001/specialists') return { data: specialists }
      if (url === '/referral-treatments/6001/availability') {
        const specialistId = Number(params.specialistId)
        const date = params.weekStart
        return {
          data: {
            calendarUnavailable: false,
            days: [{
              date,
              slots: [{
                start: `${date}T${specialistId === 501 ? '09:00' : '10:00'}:00`,
                end: `${date}T${specialistId === 501 ? '09:30' : '10:30'}:00`,
              }],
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
    vi.restoreAllMocks()
  })

  async function openPage() {
    page?.unmount()
    page = mount(AppointmentSchedulePage)
    await flushPromises()
    return page
  }

  it('TC 2.2.1 – toont specialisten van de verwijzing en de beschikbaarheid', async () => {
    const thisWeek = toDateParam(mondayOf(new Date()))
    await openPage()

    const options = page.findAll('#specialist option').map(option => option.text())
    expect(options).toEqual(['Kies een specialist', 'Noor Specialist', 'Samira Specialist'])
    expect(page.get('#schedule-heading').text()).toContain('Noor Specialist')
    expect(page.findAll('[role="option"]').map(slot => slot.text())).toContain('09:00')
    expect(api.get).toHaveBeenCalledWith('/referral-treatments/6001/availability', {
      params: { specialistId: 501, weekStart: thisWeek },
    })
  })

  it('TC 2.2.1 – laadt de beschikbaarheid opnieuw na een andere specialistkeuze', async () => {
    const thisWeek = toDateParam(mondayOf(new Date()))
    await openPage()

    await page.get('#specialist').setValue('502')
    await flushPromises()

    expect(page.get('#schedule-heading').text()).toContain('Samira Specialist')
    expect(page.findAll('[role="option"]').map(slot => slot.text())).toContain('10:00')
    expect(page.findAll('[role="option"]').map(slot => slot.text())).not.toContain('09:00')
    expect(api.get).toHaveBeenLastCalledWith('/referral-treatments/6001/availability', {
      params: { specialistId: 502, weekStart: thisWeek },
    })
  })

  it('TC 2.2.1 – laadt het volgende weekschema met de juiste weekstart', async () => {
    const nextWeek = toDateParam(addDays(mondayOf(new Date()), 7))
    await openPage()

    await page.get('nav[aria-label="Weekselectie"] button[aria-label="Volgende week bekijken"]').trigger('click')
    await flushPromises()

    expect(api.get).toHaveBeenLastCalledWith('/referral-treatments/6001/availability', {
      params: { specialistId: 501, weekStart: nextWeek },
    })
    expect(page.find('[role="status"]').text()).toContain('Beschikbare tijden geladen')
  })

  // De API levert lokale tijdsloten als Google Agenda niet kan worden geraadpleegd.
  it.each([false, true])(
    'TC 2.2.3 – laat de patiënt een tijdslot kiezen zonder Google Agenda (calendarUnavailable=%s)',
    async (calendarUnavailable) => {
      api.get.mockImplementation(async (url, { params } = {}) => {
        if (url === '/referral-treatments/6001/scheduling') return { data: context }
        if (url === '/referral-treatments/6001/specialists') return { data: specialists }
        if (url === '/referral-treatments/6001/availability') {
          const date = params.weekStart
          return {
            data: {
              calendarChecked: false,
              calendarUnavailable,
              days: [{ date: `${date}T00:00:00`, slots: [`${date}T09:00:00`] }],
            },
          }
        }
        throw new Error(`Unexpected GET ${url}`)
      })

      await openPage()

      expect(page.find('[role="alert"]').exists()).toBe(false)
      const slot = page.get('[role="option"]')
      expect(slot.text()).toBe('09:00')
      await slot.trigger('click')
      expect(slot.attributes('aria-selected')).toBe('true')

      await page.get('button[aria-label^="Inplannen"]').trigger('click')
      expect(page.get('[role="dialog"] #privacy-modal-appointment').text()).toContain('09:00')
    },
  )

  it('TC 2.2.1 – toont een duidelijke fout als de planning niet kan worden geladen', async () => {
    api.get.mockImplementation(async (url) => {
      if (url === '/referral-treatments/6001/scheduling') return { data: context }
      if (url === '/referral-treatments/6001/specialists') return { data: specialists }
      if (url === '/referral-treatments/6001/availability') throw new Error('API unavailable')
      throw new Error(`Unexpected GET ${url}`)
    })

    await openPage()

    expect(page.get('[role="alert"]').text()).toContain('weekschema kon niet worden geladen')
  })
})
