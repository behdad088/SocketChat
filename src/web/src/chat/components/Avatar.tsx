const HUES = [262, 330, 200, 160, 20, 290]

function initials(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean)
  return words.slice(0, 2).map((word) => word[0].toUpperCase()).join('') || '?'
}

function hueFor(seed: string): number {
  let hash = 0
  for (const char of seed) hash = (hash * 31 + char.charCodeAt(0)) | 0
  return HUES[Math.abs(hash) % HUES.length]
}

interface AvatarProps {
  name: string
  seed: string
  online?: boolean
}

function Avatar({ name, seed, online = false }: AvatarProps) {
  const hue = hueFor(seed)
  return (
    <span
      className="chat-avatar"
      style={{ background: `linear-gradient(135deg, hsl(${hue} 70% 62%), hsl(${hue + 40} 70% 55%))` }}
      aria-hidden="true"
    >
      {initials(name)}
      {online && <span className="chat-avatar-online" />}
    </span>
  )
}

export default Avatar
