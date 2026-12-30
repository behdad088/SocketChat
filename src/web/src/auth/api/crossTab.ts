import { userIdFromToken } from './tokenClaims.ts'
import { ACCESS_TOKEN_KEY } from './tokenStore.ts'

export interface OtherTabHandlers {
  onSignedOut(): void
  onUserChanged(): void
}

// localStorage is shared by every tab; the storage event fires only in the other tabs.
export function watchOtherTabs(
  currentUserId: () => string | null,
  handlers: OtherTabHandlers,
): () => void {
  const onStorage = (event: StorageEvent) => {
    if (event.key !== ACCESS_TOKEN_KEY) return
    if (event.newValue === null) {
      handlers.onSignedOut()
      return
    }
    if (userIdFromToken(event.newValue) !== currentUserId()) handlers.onUserChanged()
  }

  window.addEventListener('storage', onStorage)
  return () => window.removeEventListener('storage', onStorage)
}
