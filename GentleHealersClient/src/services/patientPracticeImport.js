import text from '@/features/patientPracticeImport/nl.json' with { type: 'json' }
import api from '@/services/api'

const allowedExtensions = ['.xlsx', '.xls', '.csv']
export const patientPracticeImportAccept = allowedExtensions.join(',')
const endpoint = '/admin/patient-practice-import'

export function validatePatientPracticeImportFile(file) {
  if (!file) return text.fileRequired
  const fileName = (file.name ?? '').toLowerCase()
  if (!allowedExtensions.some((extension) => fileName.endsWith(extension))) return text.unsupportedFile
  if (file.size === 0) return text.emptyFile
  if (file.size > 10 * 1024 * 1024) return text.fileTooLarge
  return ''
}

export function readPatientPracticeImportResult(data) {
  const counts = [data?.importedCount, data?.invitationEmailsSent, data?.invitationEmailsFailed]
  if (!counts.every((count) => Number.isInteger(count) && count >= 0)) throw new Error(text.genericError)
  return data
}

export function getPatientPracticeImportError(error) {
  const status = error.response?.status
  if (status === 401) return text.expiredSession
  if (status === 403) return text.forbidden
  if (status === 413) return text.fileTooLarge
  if (status === 400 && Array.isArray(error.response?.data?.errors)) return text.validationError

  const message = error.response?.data?.message
  if (typeof message === 'string' && message.trim()) return message
  if (error.request && !error.response) return text.genericError
  return text.genericError
}

function createForm(file) {
  const form = new FormData()
  form.append('file', file)
  return form
}

export async function importPatientPractice(file) {
  const response = await api.post(endpoint, createForm(file))
  return readPatientPracticeImportResult(response.data)
}

