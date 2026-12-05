import { ref } from 'vue'
import { appointmentService } from '@/features/appointments/appointmentService'
import nl from '@/features/appointments/nl.json'
import { useToast } from '@/features/shared/useToast.js'

const { showToast } = useToast()

const t = nl.appointments

// Shared dialog state and actions for the patient page and the specialist agenda.
// onChanged is called after a successful action so the page can reload its data.
export function useAppointmentActions(onChanged) {
  const cancelTarget = ref(null)
  const statusTarget = ref(null)
  const busy = ref(false)
  const actionError = ref('')

  function askCancel(appointment) {
    actionError.value = ''
    cancelTarget.value = appointment
  }

  function askStatus(appointment) {
    actionError.value = ''
    statusTarget.value = appointment
  }

  function closeDialogs() {
    cancelTarget.value = null
    statusTarget.value = null
    actionError.value = ''
  }

  async function run(request) {
    busy.value = true
    actionError.value = ''
    try {
      await request()
      closeDialogs()
      await onChanged()
    } catch (err) {
      // The API explains rule violations (e.g. within 48 hours) in data.message
      actionError.value = err.response?.data?.message ?? t.errors.action
    } finally {
      busy.value = false
    }
  }
  const addCodeTarget = ref(null)

function askAddCode(appointment) {
  actionError.value = ''
  addCodeTarget.value = appointment
}

// in closeDialogs():
addCodeTarget.value = null

const confirmAddCode = ({ treatmentCodeId }) =>
  run(async () => {
    await appointmentService.addTreatmentCode(addCodeTarget.value.id, treatmentCodeId)
    showToast(t.addCodeDialog.success)
  })

  const confirmCancel = ({ revokeAccess }) =>
    run(() => appointmentService.cancel(cancelTarget.value.id, revokeAccess))

  const confirmStatus = ({ status }) =>
    run(() => appointmentService.changeStatus(statusTarget.value.id, status))

  return {
    cancelTarget,
    statusTarget,
    busy,
    actionError,
    askCancel,
    askStatus,
    closeDialogs,
    confirmCancel,
    confirmStatus,
  }
}