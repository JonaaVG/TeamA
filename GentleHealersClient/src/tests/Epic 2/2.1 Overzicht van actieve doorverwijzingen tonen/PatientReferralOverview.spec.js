import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import api from '@/services/api'
import PatientReferralOverview from '@/views/Patient/PatientReferralOverview.vue'

const { push } = vi.hoisted(() => ({ push: vi.fn() }))

vi.mock('vue-router', () => ({
  useRouter: () => ({ push }),
}))

vi.mock('@/services/api', () => ({
  default: { get: vi.fn() },
}))

const referral = (id, overrides = {}) => ({
  referralTreatmentId: id,
  createdAt: '2026-12-01T00:00:00',
  department: 'Dermatologie',
  treatmentDescription: 'Dermatologisch consult',
  generalPractitionerName: 'Dr. Test Huisarts',
  expiresAt: '2026-12-15T00:00:00',
  ...overrides,
})

describe('PatientReferralOverview – Story 2.1', () => {
  let page

  async function openPage(data) {
    api.get.mockResolvedValueOnce({ data })
    page = mount(PatientReferralOverview)
    await flushPromises()
    return page
  }

  afterEach(() => {
    page?.unmount()
    page = undefined
    vi.clearAllMocks()
  })

  it('AC 2.1.1 toont de actieve doorverwijzing met specialisme, huisarts en afgiftedatum', async () => {
    const view = await openPage([referral(81021)])
    const rows = view.findAll('tbody tr')

    expect(api.get).toHaveBeenCalledWith('/referral/patient/referrals')
    expect(rows).toHaveLength(1)
    expect(rows[0].text()).toContain('Dermatologie')
    expect(rows[0].text()).toContain('Dermatologisch consult')
    expect(rows[0].text()).toContain('Dr. Test Huisarts')
    expect(rows[0].text()).toContain('01-12-2026')
  })

  it('AC 2.1.1 toont alle actieve doorverwijzingen zonder gegevens tussen behandelingen te verwisselen', async () => {
    const view = await openPage([
      referral(81021, { treatmentDescription: 'Dermatologisch consult', department: 'Dermatologie' }),
      referral(81022, { treatmentDescription: 'Cardiologisch consult', department: 'Cardiologie' }),
    ])
    const rows = view.findAll('tbody tr')

    expect(rows).toHaveLength(2)
    expect(rows[0].text()).toContain('Dermatologisch consult')
    expect(rows[0].text()).toContain('Dermatologie')
    expect(rows[1].text()).toContain('Cardiologisch consult')
    expect(rows[1].text()).toContain('Cardiologie')
  })

  it('AC 2.1.2 toont per behandeling de vervaldatum', async () => {
    const view = await openPage([
      referral(81021, { expiresAt: '2026-12-15T00:00:00' }),
      referral(81022, { treatmentDescription: 'Controleconsult', expiresAt: '2026-12-20T00:00:00' }),
    ])
    const rows = view.findAll('tbody tr')

    expect(rows).toHaveLength(2)
    expect(rows[0].text()).toContain('15-12-2026')
    expect(rows[1].text()).toContain('20-12-2026')
  })

  it('AC 2.1.3 toont de lege melding als de API geen actieve doorverwijzingen teruggeeft', async () => {
    const view = await openPage([])

    expect(view.get('tbody [role="status"]').text()).toBe('Er zijn geen openstaande doorverwijzingen.')
    expect(view.findAll('tbody tr')).toHaveLength(1)
    expect(view.findAll('tbody button')).toHaveLength(0)
  })

  it('toont een foutmelding en geen lege melding als ophalen mislukt', async () => {
    api.get.mockRejectedValueOnce(new Error('service unavailable'))
    page = mount(PatientReferralOverview)
    await flushPromises()

    expect(page.get('tbody [role="alert"]').text()).toBe('Doorverwijzingen konden niet worden opgehaald.')
    expect(page.find('tbody [role="status"]').exists()).toBe(false)
  })

  it('navigeert naar het plannen van de geselecteerde behandeling', async () => {
    const view = await openPage([referral(81023)])
    await view.get('tbody button').trigger('click')

    expect(push).toHaveBeenCalledWith({
      name: 'patient-appointment-scheduling',
      params: { referralTreatmentId: 81023 },
    })
  })
})
