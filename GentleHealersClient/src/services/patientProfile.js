import api from '@/services/api'

const profilePath = '/patient/profile'

export async function getPatientProfile() {
  const { data } = await api.get(profilePath)
  return data
}

export async function getPatientProfileHealthInsurers() {
  const { data } = await api.get(profilePath + '/health-insurers')
  return data
}

export async function updatePatientProfile(profile) {
  const { data } = await api.put(profilePath, profile)
  return data
}
