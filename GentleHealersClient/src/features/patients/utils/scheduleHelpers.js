export const WEEK_MS = 7 * 24 * 60 * 60 * 1000

// All helpers use local time to avoid UTC date shifts
export function mondayOf(date) {
  const d = new Date(date.getFullYear(), date.getMonth(), date.getDate())
  d.setDate(d.getDate() - ((d.getDay() + 6) % 7))
  return d
}

export function addDays(date, daysToAdd) {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate() + daysToAdd)
}

// Number of whole weeks between two Mondays
export function weeksBetween(from, to) {
  return Math.round((to - from) / WEEK_MS)
}

// "2026-12-02" (local date, no UTC conversion)
export function toDateParam(date) {
  const m = String(date.getMonth() + 1).padStart(2, '0')
  const d = String(date.getDate()).padStart(2, '0')
  return `${date.getFullYear()}-${m}-${d}`
}

export function slotStartIso(slot) {
  return typeof slot === 'string' ? slot : slot?.start ?? ''
}

export function slotKey(slot) {
  if (typeof slot === 'string') return slot
  return `${slot?.start ?? ''}_${slot?.end ?? ''}`
}

// "09:15"
export function timeLabel(slot) {
  const iso = slotStartIso(slot)
  return iso.length >= 16 ? iso.slice(11, 16) : iso
}

// "Wo 2"
export function dayLabel(iso) {
  const d = new Date(iso)
  const weekday = d.toLocaleDateString('nl-NL', { weekday: 'short' }).replace('.', '')
  return `${weekday.charAt(0).toUpperCase()}${weekday.slice(1)} ${d.getDate()}`
}

// "woensdag 2 december 2026" (for screen readers)
export function fullDayLabel(iso) {
  return new Date(iso).toLocaleDateString('nl-NL', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  })
}