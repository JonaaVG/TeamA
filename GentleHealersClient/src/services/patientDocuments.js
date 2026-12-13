import api from '@/services/api'

export async function getPatientDocuments(patientId) {
  const { data } = await api.get(`/patient/${patientId}/documents`)
  return data
}

export async function getPatientDocumentContent(patientId, recordItemId) {
  const { data } = await api.get(`/patient/${patientId}/documents/${recordItemId}/content`, {
    responseType: 'blob',
  })
  return data
}
