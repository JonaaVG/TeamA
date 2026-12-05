import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { appointmentService } from '@/features/appointments/appointmentService'
import { formatDate, formatRange } from '@/features/appointments/appointmentFormat.js'
import PatientAppointmentsPage from '@/views/Patient/PatientAppointmentsPage.vue'

vi.mock('@/features/appointments/appointmentService', () => ({
  appointmentService: {
    getMine: vi.fn(),
    getForPatient: vi.fn(),
  },
}))

vi.mock('@/features/appointments/useAppointmentActions', async () => {
  const { ref } = await vi.importActual('vue')
  return {
    useAppointmentActions: () => ({
      cancelTarget: ref(null),
      statusTarget: ref(null),
      busy: ref(false),
      actionError: ref(''),
      askCancel: vi.fn(),
      askStatus: vi.fn(),
      closeDialogs: vi.fn(),
      confirmCancel: vi.fn(),
      confirmStatus: vi.fn(),
    }),
  }
})

vi.mock('vue-router', () => ({
  RouterLink: { template: '<a><slot /></a>' },
  useRouter: () => ({ back: vi.fn() }),
}))

const makeAppointment = ({ id, daysFromNow, status, specialistName, treatmentName }) => {
  const start = new Date(Date.now() + daysFromNow * 24 * 60 * 60 * 1000)
  start.setHours(10, 0, 0, 0)
  const end = new Date(start.getTime() + 30 * 60 * 1000)

  return {
    id,
    referralTreatmentId: id * 10,
    startTime: start.toISOString(),
    endTime: end.toISOString(),
    status,
    patientName: 'Mila de Vries',
    specialistName,
    specialtyName: 'Dermatologie',
    locationName: 'Medisch Centrum Centrum',
    referrerNote: null,
    treatments: [{
      treatmentCodeId: id * 100,
      code: `TEST-${id}`,
      name: treatmentName,
      isExtra: false,
      addedByName: null,
      addedAt: null,
    }],
    actions: {
      canCancel: false,
      canReschedule: false,
      canChangeStatus: false,
      canAddTreatmentCode: false,
      canPlanFollowUp: false,
      asksRevokeAccess: false,
      revokesAutomatically: false,
    },
  }
}

const upcomingAppointment = makeAppointment({
  id: 1,
  daysFromNow: 10,
  status: 'Not completed',
  specialistName: 'Noor van Dijk',
  treatmentName: 'Dermatologisch consult',
})

const historicalAppointment = makeAppointment({
  id: 2,
  daysFromNow: -10,
  status: 'Completed',
  specialistName: 'Samira Bakker',
  treatmentName: 'Controleconsult',
})

const mountPage = async () => {
  const wrapper = mount(PatientAppointmentsPage, {
    global: {
      stubs: {
        RouterLink: { template: '<a><slot /></a>' },
        ArrowLeft: true,
        CancelAppointmentDialog: true,
        ChangeStatusDialog: true,
      },
    },
  })
  await flushPromises()
  return wrapper
}

describe('PatientAppointmentsPage – Story 2.6', () => {
  let wrapper

  beforeEach(() => {
    vi.clearAllMocks()
    appointmentService.getMine.mockResolvedValue([upcomingAppointment, historicalAppointment])
  })

  afterEach(() => wrapper?.unmount())

  it('loads the patient appointments and shows all required details for future appointments', async () => {
    wrapper = await mountPage()

    expect(appointmentService.getMine).toHaveBeenCalledOnce()
    expect(wrapper.get('#page-title').text()).toBe('Afsprakenoverzicht')
    expect(wrapper.findAll('#appointments-panel article')).toHaveLength(1)

    const card = wrapper.get('#appointments-panel article').text()
    expect(card).toContain(formatDate(upcomingAppointment.startTime))
    expect(card).toContain(formatRange(upcomingAppointment.startTime, upcomingAppointment.endTime))
    expect(card).toContain('Dermatologisch consult')
    expect(card).toContain('Noor van Dijk')
    expect(card).toContain('Medisch Centrum Centrum')
    expect(card).toContain('Dermatologie')
  })

  it('shows historical appointments when the patient selects the history tab', async () => {
    wrapper = await mountPage()

    await wrapper.get('#tab-history').trigger('click')
    await flushPromises()

    expect(wrapper.findAll('#appointments-panel article')).toHaveLength(1)
    const card = wrapper.get('#appointments-panel article').text()
    expect(card).toContain(formatDate(historicalAppointment.startTime))
    expect(card).toContain(formatRange(historicalAppointment.startTime, historicalAppointment.endTime))
    expect(card).toContain('Controleconsult')
    expect(card).toContain('Samira Bakker')
    expect(card).not.toContain('Dermatologisch consult')
  })

  it('shows a clear empty state for both appointment tabs', async () => {
    appointmentService.getMine.mockResolvedValueOnce([])
    wrapper = await mountPage()

    expect(wrapper.text()).toContain('Je hebt geen geplande afspraken.')
    expect(wrapper.findAll('#appointments-panel article')).toHaveLength(0)

    await wrapper.get('#tab-history').trigger('click')
    expect(wrapper.text()).toContain('Er zijn nog geen eerdere afspraken.')
  })

  it('shows an API error instead of the empty state and retries loading', async () => {
    appointmentService.getMine
      .mockRejectedValueOnce(new Error('Tijdelijke fout'))
      .mockResolvedValueOnce([upcomingAppointment])
    wrapper = await mountPage()

    expect(wrapper.get('[role="alert"]').text()).toContain('De afspraken konden niet worden geladen. Probeer het opnieuw.')
    expect(wrapper.text()).not.toContain('Je hebt geen geplande afspraken.')

    await wrapper.get('button').trigger('click')
    await flushPromises()

    expect(appointmentService.getMine).toHaveBeenCalledTimes(2)
    expect(wrapper.findAll('#appointments-panel article')).toHaveLength(1)
    expect(wrapper.text()).toContain('Dermatologisch consult')
  })

  it('announces the appointment count and updates it when changing tabs', async () => {
    wrapper = await mountPage()

    expect(wrapper.get('[role="status"]').text()).toContain('Komende afspraken: 1 afspraak')
    await wrapper.get('#tab-history').trigger('click')

    expect(wrapper.get('[role="status"]').text()).toContain('Eerdere afspraken: 1 afspraak')
  })
})
