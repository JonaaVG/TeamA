const dateFmt = new Intl.DateTimeFormat('nl-NL', {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
})
const dayFmt = new Intl.DateTimeFormat('nl-NL', { day: 'numeric', month: 'long' })
const weekdayFmt = new Intl.DateTimeFormat('nl-NL', { weekday: 'long', day: 'numeric', month: 'long' })
const timeFmt = new Intl.DateTimeFormat('nl-NL', { hour: '2-digit', minute: '2-digit' })

export const formatDate = (iso) => dateFmt.format(new Date(iso))
export const formatDay = (date) => dayFmt.format(date)
export const formatWeekday = (date) => weekdayFmt.format(date)
export const formatTime = (iso) => timeFmt.format(new Date(iso))
export const formatRange = (start, end) => `${formatTime(start)}–${formatTime(end)}`

// Monday as first day of the week, local time
export function startOfWeek(date) {
  const d = new Date(date)
  d.setHours(0, 0, 0, 0)
  d.setDate(d.getDate() - ((d.getDay() + 6) % 7))
  return d
}

export function addDays(date, days) {
  const d = new Date(date)
  d.setDate(d.getDate() + days)
  return d
}

export const sameDay = (a, b) => a.toDateString() === b.toDateString()

const dateTimeFmt = new Intl.DateTimeFormat('nl-NL', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
})
export const formatDateTime = (iso) => dateTimeFmt.format(new Date(iso))

// "Woensdag 07 December"
export const formatDialogDate = (value) =>
  new Intl.DateTimeFormat('nl-NL', { weekday: 'long', day: '2-digit', month: 'long' })
    .format(new Date(value))
    .replace(/\b\p{L}/gu, (c) => c.toUpperCase())