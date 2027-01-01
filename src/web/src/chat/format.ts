const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const DAY_MS = 24 * 60 * 60 * 1000

function pad(value: number): string {
  return String(value).padStart(2, '0')
}

function startOfDay(date: Date): number {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime()
}

function daysAgo(date: Date, now: Date): number {
  return Math.round((startOfDay(now) - startOfDay(date)) / DAY_MS)
}

export function formatTime(iso: string): string {
  const date = new Date(iso)
  return `${pad(date.getHours())}:${pad(date.getMinutes())}`
}

function formatDate(date: Date): string {
  return `${pad(date.getDate())}/${pad(date.getMonth() + 1)}/${date.getFullYear()}`
}

export function formatListTime(iso: string, now: Date): string {
  const date = new Date(iso)
  const days = daysAgo(date, now)
  if (days <= 0) return formatTime(iso)
  if (days === 1) return 'Yesterday'
  if (days < 7) return WEEKDAYS[date.getDay()]
  return formatDate(date)
}

export function formatLastSeen(iso: string | null, now: Date): string {
  if (!iso) return ''
  const days = daysAgo(new Date(iso), now)
  if (days <= 0) return `last seen today at ${formatTime(iso)}`
  if (days === 1) return `last seen yesterday at ${formatTime(iso)}`
  return `last seen ${formatDate(new Date(iso))}`
}

export function formatCallDuration(seconds: number): string {
  const hours = Math.floor(seconds / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(seconds % 60)}` : `${minutes}:${pad(seconds % 60)}`
}
