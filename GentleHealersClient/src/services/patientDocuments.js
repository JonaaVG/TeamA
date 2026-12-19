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

export async function getPatientRecordItems(patientId) {
  const { data } = await api.get(`/patient/${patientId}/record-items`)
  return data
}

export async function getPatientTreatmentHistory(patientId) {
  const { data } = await api.get(`/patient/${patientId}/record-items/treatment-history`)
  return data
}

export async function savePatientRecordItem(patientId, form) {
  const body = new FormData()
  body.append('type', form.type)
  body.append('title', form.title)
  body.append('content', form.content)
  if (form.file) body.append('file', form.file)
  const { data } = await api.post(`/patient/${patientId}/record-items/with-document`, body)
  return data
}

export async function getPatientRecordPatient(patientId) {
  const { data } = await api.get(`/patient/${patientId}/record-summary`)
  return data
}
