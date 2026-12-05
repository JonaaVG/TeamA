import api from '@/services/api'
import { toDateParam } from '@/features/patients/utils/scheduleHelpers'

function formatLocalDate(value) {
  const date = value instanceof Date ? value : new Date(value)
  if (Number.isNaN(date.getTime())) return null
  return toDateParam(date)
}

export const appointmentService = {
  // Patient: own appointments (patient id comes from the JWT on the server)
  getMine: () => api.get('/appointments/mine').then((r) => r.data),

  // Patient / Administrative staff: appointments of one patient
  getForPatient: (patientId) =>
    api.get(`/appointments/patient/${patientId}`).then((r) => r.data),

  // Specialist: own agenda, returns { appointments, unavailability }
  getAgenda: (from, to, specialistId = null) => {
    const formattedFrom = formatLocalDate(from)
    const formattedTo = formatLocalDate(to)

    if (!formattedFrom || !formattedTo) {
      return Promise.reject(new Error('Ongeldig datumbereik'))
    }

    return api
      .get('/appointments/agenda', {
        params: {
          ...(specialistId ? { specialistId } : {}),
          from: formattedFrom,
          to: formattedTo,
        },
      })
      .then((r) => r.data)
  },

  cancel: (id, revokeAccess) =>
    api.post(`/appointments/${id}/cancel`, { revokeAccess }).then((r) => r.data),

  changeStatus: (id, status) =>
    api.patch(`/appointments/${id}/status`, { status }).then((r) => r.data),

  addTreatmentCode: (id, treatmentCodeId) =>
    api.post(`/appointments/${id}/treatments`, { treatmentCodeId }).then((r) => r.data),
}