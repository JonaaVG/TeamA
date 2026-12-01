import api from '@/services/api'

export async function getGoogleCalendarStatus() {
  const { data } = await api.get('/specialists/me/google-calendar')
  return data // { isConnected, needsReconnect, connectedAt }
}

export async function startGoogleCalendarConnect() {
  const { data } = await api.post('/specialists/me/google-calendar/connect')
  return data.url
}
